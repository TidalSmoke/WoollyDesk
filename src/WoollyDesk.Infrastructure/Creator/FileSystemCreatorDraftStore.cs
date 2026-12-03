using System.Text.Json;
using System.Text.RegularExpressions;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Creator;

/// <summary>
/// 创作草稿持久化：CreatorDrafts/&lt;draftId&gt;/draft.json。
/// 草稿资源只位于应用私有目录，不会被正式主题或桌面引用。
/// </summary>
public sealed class FileSystemCreatorDraftStore : ICreatorDraftStore
{
    private const string DraftFileName = "draft.json";
    private static readonly Regex DraftIdPattern = new(
        "^[a-z0-9][a-z0-9_-]{0,63}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly AppPaths _paths;

    public FileSystemCreatorDraftStore(AppPaths paths)
    {
        _paths = paths;
    }

    public string GetDraftDirectory(string draftId)
    {
        if (!DraftIdPattern.IsMatch(draftId))
        {
            throw new ArgumentException("草稿 ID 无效。", nameof(draftId));
        }

        var directory = Path.GetFullPath(Path.Combine(_paths.CreatorDraftsDirectory, draftId));
        if (!PathSafety.IsPathWithin(directory, _paths.CreatorDraftsDirectory))
        {
            throw new InvalidOperationException("草稿路径越界。");
        }

        return directory;
    }

    public Task SaveAsync(CreatorDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();

        var directory = GetDraftDirectory(draft.DraftId);
        Directory.CreateDirectory(directory);
        draft.UpdatedUtc = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(draft, WoollyJson.Journal);
        AtomicFile.WriteAllText(Path.Combine(directory, DraftFileName), json);
        return Task.CompletedTask;
    }

    public Task<CreatorDraft?> LoadAsync(string draftId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = GetDraftDirectory(draftId);
        var path = Path.Combine(directory, DraftFileName);
        if (!File.Exists(path))
        {
            return Task.FromResult<CreatorDraft?>(null);
        }

        try
        {
            var draft = JsonSerializer.Deserialize<CreatorDraft>(File.ReadAllBytes(path), WoollyJson.Journal);
            return Task.FromResult(draft);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Task.FromResult<CreatorDraft?>(null);
        }
    }

    public Task<IReadOnlyList<CreatorDraftSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<CreatorDraftSummary>();
        if (!Directory.Exists(_paths.CreatorDraftsDirectory))
        {
            return Task.FromResult<IReadOnlyList<CreatorDraftSummary>>(result);
        }

        foreach (var directory in Directory.EnumerateDirectories(_paths.CreatorDraftsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var draftId = Path.GetFileName(directory);
            if (!DraftIdPattern.IsMatch(draftId))
            {
                continue;
            }

            var path = Path.Combine(directory, DraftFileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var draft = JsonSerializer.Deserialize<CreatorDraft>(File.ReadAllBytes(path), WoollyJson.Journal);
                if (draft is not null)
                {
                    result.Add(new CreatorDraftSummary(
                        draft.DraftId,
                        draft.ThemeId,
                        draft.Name,
                        draft.Categories.Count,
                        draft.UpdatedUtc));
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // 单个损坏草稿不影响其他草稿列表。
            }
        }

        return Task.FromResult<IReadOnlyList<CreatorDraftSummary>>(
            result.OrderByDescending(static d => d.UpdatedUtc).ToList());
    }
}