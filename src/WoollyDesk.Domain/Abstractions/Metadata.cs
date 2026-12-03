using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Domain.Abstractions;

/// <summary>桌面文件夹与分类映射的持久化。数据库损坏时允许降级为空数据。</summary>
public interface IFolderMetadataRepository
{
    /// <summary>按路径写入或更新文件夹记录，返回稳定的 FolderId。</summary>
    Task<string> UpsertAsync(DesktopFolder folder, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default);

    Task SetCategoryAsync(
        string folderId,
        CategoryId category,
        CategoryAssignmentSource source,
        bool confirmed,
        CancellationToken cancellationToken = default);

    Task ClearCategoryAsync(string folderId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, FolderCategoryMapping>> GetCategoryMappingsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FolderRecord>> GetRecentAsync(int limit, CancellationToken cancellationToken = default);
}

public interface IAppSettingsRepository
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);
}