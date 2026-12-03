using Microsoft.Extensions.Logging;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Application.Matching;

public enum SuggestionSource
{
    Rule,
    UserHistory,
    Ai,
}

public sealed record MatchingSuggestion(
    string FolderId,
    string FolderName,
    CategoryId? Category,
    double Confidence,
    SuggestionSource Source,
    string? Reason,
    bool NeedsAi);

public sealed record MatchingResult(
    IReadOnlyList<MatchingSuggestion> Suggestions,
    bool AiAttempted,
    string? AiMessage);

public sealed record AiProviderAvailability(
    bool Ready,
    string ProviderId,
    string ProviderName,
    bool Enabled,
    bool HasApiKey,
    string? Message);

/// <summary>
/// 三级匹配编排：本地规则 → AI → 人工。
/// 本服务只产生建议，不写入文件夹分类，不触发任何文件系统修改。
/// </summary>
public sealed class AiMatchingService
{
    private const int BatchSize = 30;

    private readonly LocalCategoryRuleEngine _rules;
    private readonly IAiProviderClient _client;
    private readonly IAiProviderConfigRepository _configs;
    private readonly IAppSettingsRepository _settings;
    private readonly ICredentialStore _credentials;
    private readonly ILogger<AiMatchingService> _logger;

    public AiMatchingService(
        LocalCategoryRuleEngine rules,
        IAiProviderClient client,
        IAiProviderConfigRepository configs,
        IAppSettingsRepository settings,
        ICredentialStore credentials,
        ILogger<AiMatchingService> logger)
    {
        _rules = rules;
        _client = client;
        _configs = configs;
        _settings = settings;
        _credentials = credentials;
        _logger = logger;
    }

    public async Task<AiProviderAvailability> GetAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        var config = await ResolveConfigAsync(cancellationToken);
        if (config is null)
        {
            return new AiProviderAvailability(false, string.Empty, "未配置", false, false, "未找到 AI 服务商配置。");
        }

        var hasKey = config.Kind == AiProviderKind.Ollama || _credentials.HasSecret(config.ProviderId);

        if (!config.Enabled)
        {
            return new AiProviderAvailability(false, config.ProviderId, AiProviderCatalog.DisplayName(config.ProviderId), false, hasKey,
                "AI 未启用，仅使用本地规则。");
        }

        if (config.Kind != AiProviderKind.Ollama && !hasKey)
        {
            return new AiProviderAvailability(false, config.ProviderId, AiProviderCatalog.DisplayName(config.ProviderId), true, false,
                "缺少 API Key，仅使用本地规则。");
        }

        return new AiProviderAvailability(true, config.ProviderId, AiProviderCatalog.DisplayName(config.ProviderId), true, hasKey, null);
    }

    public async Task<MatchingResult> AnalyzeAsync(
        IReadOnlyList<DesktopFolderState> folders,
        CancellationToken cancellationToken = default,
        Func<string, IReadOnlyList<AiFolderInput>, Task<IReadOnlySet<string>>>? selectAiFolders = null)
    {
        var manual = folders
            .Where(static folder => folder.CanApply &&
                                    folder.Category is not null &&
                                    folder.CategorySource == CategoryAssignmentSource.Manual)
            .GroupBy(static folder => folder.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(
                static group => group.Key,
                static group => group.First().Category!.Value,
                StringComparer.CurrentCultureIgnoreCase);

        var candidates = folders
            .Where(folder => folder.CanApply &&
                             !(folder.Category is not null &&
                               folder.CategorySource == CategoryAssignmentSource.Manual))
            .ToList();

        var ruleSuggestions = _rules.Suggest(candidates, manual);
        var suggestions = ruleSuggestions
            .Select(static suggestion => new MatchingSuggestion(
                suggestion.FolderId,
                suggestion.FolderName,
                suggestion.Category,
                suggestion.Confidence,
                suggestion.FromHistory ? SuggestionSource.UserHistory : SuggestionSource.Rule,
                suggestion.Reason,
                suggestion.NeedsAi))
            .ToList();

        var unresolved = suggestions.Where(static suggestion => suggestion.Category is null).ToList();
        if (unresolved.Count == 0)
        {
            return new MatchingResult(suggestions, false, null);
        }

        var config = await ResolveConfigAsync(cancellationToken);
        if (config is null || !config.Enabled)
        {
            return new MatchingResult(suggestions, false, "AI 未启用，已仅使用本地规则。");
        }

        var apiKey = _credentials.GetSecret(config.ProviderId);
        if (config.Kind != AiProviderKind.Ollama && string.IsNullOrWhiteSpace(apiKey))
        {
            return new MatchingResult(suggestions, false, "缺少 API Key，已仅使用本地规则。");
        }

        var folderById = candidates.ToDictionary(static folder => folder.FolderId, StringComparer.Ordinal);
        var inputs = unresolved
            .Where(suggestion => folderById.ContainsKey(suggestion.FolderId))
            .Select(suggestion => new AiFolderInput(suggestion.FolderId, suggestion.FolderName))
            .ToList();

        if (selectAiFolders is not null)
        {
            var provider = AiProviderCatalog.DisplayName(config.ProviderId);
            var approved = await selectAiFolders($"{provider} · {config.BaseUrl}", inputs);
            cancellationToken.ThrowIfCancellationRequested();
            inputs = inputs.Where(input => approved.Contains(input.FolderId)).ToList();
            if (inputs.Count == 0)
            {
                return new MatchingResult(suggestions, false, "本次仅使用本地规则，未发送文件夹名称。");
            }
        }

        var aiItems = new Dictionary<string, AiClassificationItem>(StringComparer.Ordinal);
        var errors = new List<string>();

        using var semaphore = new SemaphoreSlim(Math.Clamp(config.MaxConcurrency, 1, 8));

        var tasks = inputs.Chunk(BatchSize).Select(async batch =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                var result = await _client.ClassifyAsync(config, apiKey, batch, cancellationToken);

                if (result.Success)
                {
                    var batchIds = batch.Select(static input => input.FolderId).ToHashSet(StringComparer.Ordinal);
                    lock (aiItems)
                    {
                        foreach (var item in result.Items)
                        {
                            if (batchIds.Contains(item.FolderId))
                            {
                                aiItems[item.FolderId] = item;
                            }
                        }
                    }
                }
                else if (!string.IsNullOrWhiteSpace(result.Error))
                {
                    lock (errors)
                    {
                        errors.Add(result.Error!);
                    }
                }
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);

        var merged = new List<MatchingSuggestion>(suggestions.Count);
        foreach (var suggestion in suggestions)
        {
            if (suggestion.Category is not null)
            {
                merged.Add(suggestion);
                continue;
            }

            if (aiItems.TryGetValue(suggestion.FolderId, out var item) &&
                CategoryCatalog.TryParse(item.CategoryKey, out var category))
            {
                merged.Add(new MatchingSuggestion(
                    suggestion.FolderId,
                    suggestion.FolderName,
                    category,
                    item.Confidence,
                    SuggestionSource.Ai,
                    item.Reason,
                    false));
            }
            else
            {
                merged.Add(suggestion);
            }
        }

        var message = errors.Count > 0
            ? string.Join("；", errors.Distinct(StringComparer.Ordinal).Take(2))
            : null;

        _logger.LogInformation(
            "智能匹配完成：候选 {Candidates} 个，规则命中 {Rules} 个，AI 生效 {Ai} 个，错误 {Errors} 个。",
            candidates.Count,
            suggestions.Count(static s => s.Category is not null),
            merged.Count(static s => s.Source == SuggestionSource.Ai),
            errors.Count);

        return new MatchingResult(merged, true, message);
    }

    private async Task<AiProviderConfig?> ResolveConfigAsync(CancellationToken cancellationToken)
    {
        var activeId = await _settings.GetAsync(AppSettingKeys.ActiveAiProviderId, cancellationToken);
        if (string.IsNullOrWhiteSpace(activeId))
        {
            activeId = AiProviderCatalog.DeepSeekId;
        }

        return await _configs.GetAsync(activeId, cancellationToken);
    }
}