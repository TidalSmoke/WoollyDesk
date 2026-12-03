using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Application.Creator;

/// <summary>个人图标库用例：收藏当前成果、把库图标导入草稿、移除库条目。</summary>
public sealed class PersonalIconLibraryService
{
    private readonly IPersonalIconLibraryStore _library;
    private readonly CreatorStudioService _studio;
    private readonly ILogger<PersonalIconLibraryService> _logger;

    public PersonalIconLibraryService(
        IPersonalIconLibraryStore library,
        CreatorStudioService studio,
        ILogger<PersonalIconLibraryService> logger)
    {
        _library = library;
        _studio = studio;
        _logger = logger;
    }

    public Task<IReadOnlyList<PersonalIconEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        _library.ListAsync(cancellationToken);

    public async Task<PersonalIconResult> SaveCurrentAsync(
        CreatorDraft draft,
        CategoryId category,
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var key = CategoryCatalog.ToKey(category);
        if (!draft.Categories.TryGetValue(key, out var asset))
        {
            return new PersonalIconResult(false, "当前分类还没有可收藏的图标。", null);
        }

        try
        {
            var png = _studio.ResolveDraftPath(draft, asset.ProcessedPngRelativePath);
            var ico = _studio.ResolveDraftPath(draft, asset.IcoRelativePath);
            var displayName = string.IsNullOrWhiteSpace(name)
                ? CategoryCatalog.DisplayNameOf(category)
                : name;
            var entry = await _library.AddAsync(
                displayName,
                key,
                png,
                ico,
                asset.SourceFileName,
                cancellationToken);
            return new PersonalIconResult(true, null, entry);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "收藏图标到个人库失败：{Category}", category);
            return new PersonalIconResult(false, "收藏失败：" + ex.Message, null);
        }
    }

    public async Task<CreatorAssetResult> ImportAsync(
        CreatorDraft draft,
        CategoryId category,
        PersonalIconEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            var png = _library.GetPngPath(entry);
            if (!File.Exists(png))
            {
                return new CreatorAssetResult(false, "图标库资源已不存在。", category, null);
            }

            return await _studio.ImportAssetAsync(draft, category, png, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "从个人库导入图标失败：{IconId}", entry.IconId);
            return new CreatorAssetResult(false, "从图标库导入失败：" + ex.Message, category, null);
        }
    }

    public async Task<PersonalIconResult> RemoveAsync(
        PersonalIconEntry entry,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        try
        {
            var removed = await _library.RemoveAsync(entry.IconId, cancellationToken);
            return removed
                ? new PersonalIconResult(true, null, entry)
                : new PersonalIconResult(false, "图标库条目不存在或无法移除。", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "移除图标库条目失败：{IconId}", entry.IconId);
            return new PersonalIconResult(false, "移除失败：" + ex.Message, null);
        }
    }

    public string GetPngPath(PersonalIconEntry entry) => _library.GetPngPath(entry);
}