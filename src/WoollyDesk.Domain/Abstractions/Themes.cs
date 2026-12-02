using WoollyDesk.Domain.Themes;

namespace WoollyDesk.Domain.Abstractions;

public interface IThemeRepository
{
    Task<IReadOnlyList<InstalledTheme>> ListAsync(CancellationToken cancellationToken = default);

    Task<InstalledTheme?> GetAsync(string themeId, CancellationToken cancellationToken = default);

    /// <summary>返回某主题某分类的 ICO 绝对路径；主题或分类缺失时返回 null。</summary>
    Task<string?> GetIconPathAsync(string themeId, string categoryKey, CancellationToken cancellationToken = default);
}

public sealed record ThemeImportResult(bool Success, InstalledTheme? Theme, string? Error);

public sealed record ThemeImportProgress(string Stage, int CompletedEntries = 0, int TotalEntries = 0);

public interface IThemeInstaller
{
    /// <summary>从 ZIP 安全导入主题；任何不安全条目都会导致整包拒绝。</summary>
    Task<ThemeImportResult> ImportFromZipAsync(
        string zipPath,
        CancellationToken cancellationToken = default,
        IProgress<ThemeImportProgress>? progress = null);
}

public sealed record ThemeRemovalResult(
    bool Success,
    string? Error,
    IReadOnlyList<string> ReferencingFolders);

public interface IThemeRemovalService
{
    /// <summary>
    /// 安全移除主题：被真实文件夹图标引用时拒绝；
    /// 其他情况移动到应用私有归档目录，不直接删除用户可见资源。
    /// </summary>
    Task<ThemeRemovalResult> RemoveAsync(string themeId, CancellationToken cancellationToken = default);
}