using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Seasons;
using WoollyDesk.Domain.Themes;

namespace WoollyDesk.Application.Seasons;

public sealed record SeasonEvaluation(
    DateOnly Date,
    SeasonRule? Season,
    HolidayRule? Holiday,
    string? TargetThemeId,
    string? TargetThemeName,
    string Reason,
    bool ManualOverride,
    bool TargetMissing,
    bool Paused,
    SeasonSwitchMode Mode);

public sealed record SeasonStartupCheck(
    SeasonEvaluation Evaluation,
    bool ShouldPrompt,
    bool ShouldAutoApply,
    bool UpToDate,
    string? Message);

public sealed record SeasonApplyResult(
    bool Applied,
    bool ThemeSwitched,
    int FoldersApplied,
    string Message);

/// <summary>
/// 季节/节日主题调度。优先级：手动锁定 &gt; 节日 &gt; 季节 &gt; 保持当前。
/// 切换仅通过 DesktopSession 与统一图标事务引擎执行；缺少目标主题时保持现状。
/// </summary>
public sealed class SeasonThemeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
    };

    private readonly IAppSettingsRepository _settings;
    private readonly IThemeRepository _themes;
    private readonly DesktopSession _session;
    private readonly IClock _clock;
    private readonly ILogger<SeasonThemeService> _logger;

    public SeasonThemeService(
        IAppSettingsRepository settings,
        IThemeRepository themes,
        DesktopSession session,
        IClock clock,
        ILogger<SeasonThemeService> logger)
    {
        _settings = settings;
        _themes = themes;
        _session = session;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IReadOnlyList<SeasonRule>> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        var json = await _settings.GetAsync(AppSettingKeys.SeasonRulesJson, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return SeasonCalendar.CreateDefaultRules();
        }

        try
        {
            var rules = JsonSerializer.Deserialize<List<SeasonRule>>(json, JsonOptions);
            if (rules is null || rules.Count == 0 || rules.Any(rule => !SeasonCalendar.IsValidRule(rule)))
            {
                return SeasonCalendar.CreateDefaultRules();
            }

            return rules;
        }
        catch (JsonException)
        {
            return SeasonCalendar.CreateDefaultRules();
        }
    }

    public async Task SaveRulesAsync(IReadOnlyList<SeasonRule> rules, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(rules, JsonOptions);
        await _settings.SetAsync(AppSettingKeys.SeasonRulesJson, json, cancellationToken);
    }

    public async Task<IReadOnlyList<HolidayRule>> GetHolidaysAsync(CancellationToken cancellationToken = default)
    {
        var json = await _settings.GetAsync(AppSettingKeys.SeasonHolidaysJson, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<HolidayRule>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public async Task SaveHolidaysAsync(IReadOnlyList<HolidayRule> holidays, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(holidays, JsonOptions);
        await _settings.SetAsync(AppSettingKeys.SeasonHolidaysJson, json, cancellationToken);
    }

    public async Task<SeasonSwitchMode> GetModeAsync(CancellationToken cancellationToken = default)
    {
        var value = await _settings.GetAsync(AppSettingKeys.SeasonMode, cancellationToken);
        return value?.ToLowerInvariant() switch
        {
            "auto" => SeasonSwitchMode.Auto,
            "off" => SeasonSwitchMode.Off,
            _ => SeasonSwitchMode.Remind,
        };
    }

    public Task SetModeAsync(SeasonSwitchMode mode, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(AppSettingKeys.SeasonMode, mode.ToString().ToLowerInvariant(), cancellationToken);

    public async Task<bool> IsPausedAsync(CancellationToken cancellationToken = default) =>
        string.Equals(
            await _settings.GetAsync(AppSettingKeys.SeasonPaused, cancellationToken),
            "1",
            StringComparison.Ordinal);

    public Task SetPausedAsync(bool paused, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(AppSettingKeys.SeasonPaused, paused ? "1" : "0", cancellationToken);

    public async Task<string?> GetManualThemeAsync(CancellationToken cancellationToken = default)
    {
        var value = await _settings.GetAsync(AppSettingKeys.SeasonManualThemeId, cancellationToken);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public Task SetManualThemeAsync(string? themeId, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(AppSettingKeys.SeasonManualThemeId, themeId ?? string.Empty, cancellationToken);

    public async Task<SeasonEvaluation> EvaluateAsync(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var today = date ?? DateOnly.FromDateTime(_clock.UtcNow.LocalDateTime);
        var rules = await GetRulesAsync(cancellationToken);
        var holidays = await GetHolidaysAsync(cancellationToken);
        var mode = await GetModeAsync(cancellationToken);
        var paused = await IsPausedAsync(cancellationToken);
        var manualThemeId = await GetManualThemeAsync(cancellationToken);

        var season = SeasonCalendar.ResolveSeason(today, rules);
        var holiday = SeasonCalendar.ResolveHoliday(today, holidays);

        string? targetId = null;
        string? targetName = null;
        var reason = "当前日期不属于任何季节规则";
        var manualOverride = false;
        var missing = false;

        if (!string.IsNullOrWhiteSpace(manualThemeId))
        {
            manualOverride = true;
            var theme = await _themes.GetAsync(manualThemeId, cancellationToken);
            if (theme is null)
            {
                missing = true;
                reason = "手动锁定的主题未安装，保持当前图标";
            }
            else
            {
                targetId = theme.ThemeId;
                targetName = theme.Name;
                reason = "手动锁定主题";
            }
        }
        else if (holiday is not null && !string.IsNullOrWhiteSpace(holiday.ThemeId))
        {
            var theme = await _themes.GetAsync(holiday.ThemeId, cancellationToken);
            if (theme is null)
            {
                missing = true;
                reason = $"节日「{holiday.Name}」指定的主题未安装，保持当前图标";
            }
            else
            {
                targetId = theme.ThemeId;
                targetName = theme.Name;
                reason = $"节日「{holiday.Name}」主题";
            }
        }
        else if (season is not null && !string.IsNullOrWhiteSpace(season.ThemeId))
        {
            var theme = await _themes.GetAsync(season.ThemeId, cancellationToken);
            if (theme is null)
            {
                missing = true;
                reason = $"{SeasonCalendar.DisplayName(season.Season)}主题未安装，保持当前图标";
            }
            else
            {
                targetId = theme.ThemeId;
                targetName = theme.Name;
                reason = $"{SeasonCalendar.DisplayName(season.Season)}季节主题";
            }
        }
        else if (season is not null)
        {
            reason = $"{SeasonCalendar.DisplayName(season.Season)}未指定主题";
        }

        return new SeasonEvaluation(
            today,
            season,
            holiday,
            targetId,
            targetName,
            reason,
            manualOverride,
            missing,
            paused,
            mode);
    }

    public async Task<SeasonStartupCheck> CheckStartupAsync(
        DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        var evaluation = await EvaluateAsync(date, cancellationToken);

        if (evaluation.TargetThemeId is null)
        {
            return new SeasonStartupCheck(evaluation, false, false, false, evaluation.Reason);
        }

        var matched = _session.Folders
            .Where(static folder => folder.CanApply && folder.Category is not null)
            .ToList();

        var upToDate = string.Equals(
                           evaluation.TargetThemeId,
                           _session.CurrentThemeId,
                           StringComparison.OrdinalIgnoreCase) &&
                       matched.All(static folder => folder.UsesCurrentThemeIcon);

        if (upToDate)
        {
            return new SeasonStartupCheck(evaluation, false, false, true, "当前主题已符合季节规则。");
        }

        if (evaluation.Mode == SeasonSwitchMode.Off)
        {
            return new SeasonStartupCheck(evaluation, false, false, false, "季节主题切换已关闭。");
        }

        if (evaluation.Paused)
        {
            return new SeasonStartupCheck(evaluation, false, false, false, "季节主题切换已暂停。");
        }

        if (evaluation.Mode == SeasonSwitchMode.Auto)
        {
            return new SeasonStartupCheck(evaluation, false, true, false, null);
        }

        var lastPrompt = await _settings.GetAsync(AppSettingKeys.SeasonLastPromptDate, cancellationToken);
        var todayText = evaluation.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (string.Equals(lastPrompt, todayText, StringComparison.Ordinal))
        {
            return new SeasonStartupCheck(evaluation, false, false, false, "今日已提醒过季节主题切换。");
        }

        return new SeasonStartupCheck(evaluation, true, false, false, null);
    }

    public Task MarkPromptedAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(
            AppSettingKeys.SeasonLastPromptDate,
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            cancellationToken);

    public async Task<SeasonApplyResult> ApplyAsync(
        SeasonEvaluation evaluation,
        bool applyToDesktop,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(evaluation.TargetThemeId))
        {
            return new SeasonApplyResult(false, false, 0, evaluation.Reason);
        }

        var theme = await _themes.GetAsync(evaluation.TargetThemeId, cancellationToken);
        if (theme is null)
        {
            return new SeasonApplyResult(false, false, 0, "目标主题未安装，保持当前图标不变。");
        }

        var switched = !string.Equals(
            _session.CurrentThemeId,
            theme.ThemeId,
            StringComparison.OrdinalIgnoreCase);

        if (switched)
        {
            await _session.SetCurrentThemeAsync(theme.ThemeId, cancellationToken);
        }

        var matchedFolders = _session.Folders
            .Where(static folder => folder.CanApply && folder.Category is not null)
            .ToList();

        var alreadyApplied = matchedFolders.Count > 0 &&
                             matchedFolders.All(static folder => folder.UsesCurrentThemeIcon);

        var applied = 0;
        if (applyToDesktop && !alreadyApplied && matchedFolders.Count > 0)
        {
            var result = await _session.ApplyAsync(
                matchedFolders.Select(static folder => folder.FolderId).ToList(),
                rollbackOnFailure: false,
                cancellationToken);

            applied = result.Items.Count(static item => item.Status == IconOperationStatus.Succeeded);
            await _session.ScanAsync(cancellationToken);
        }

        await _settings.SetAsync(
            AppSettingKeys.SeasonLastAppliedThemeId,
            theme.ThemeId,
            cancellationToken);

        _logger.LogInformation(
            "季节主题应用：{ThemeId}，切换={Switched}，应用文件夹={Applied}",
            theme.ThemeId,
            switched,
            applied);

        var message = switched
            ? $"已切换到「{theme.Name}」" + (applied > 0 ? $"，并应用到 {applied} 个文件夹。" : "。")
            : applied > 0
                ? $"已将「{theme.Name}」应用到 {applied} 个文件夹。"
                : "当前主题与文件夹已符合季节规则。";

        return new SeasonApplyResult(true, switched, applied, message);
    }
}