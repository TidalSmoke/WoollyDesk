using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Themes;

/// <summary>
/// 安全移除主题：
/// 1. 内置主题不可移除；
/// 2. 任何真实桌面文件夹仍引用该主题图标时拒绝；
/// 3. 其他情况移动到应用私有 RemovedThemes 归档目录，不执行删除。
/// </summary>
public sealed class FileSystemThemeRemovalService : IThemeRemovalService
{
    private readonly IThemeRepository _themes;
    private readonly IDesktopScanner _scanner;
    private readonly AppPaths _paths;
    private readonly ILogger<FileSystemThemeRemovalService> _logger;

    public FileSystemThemeRemovalService(
        IThemeRepository themes,
        IDesktopScanner scanner,
        AppPaths paths,
        ILogger<FileSystemThemeRemovalService> logger)
    {
        _themes = themes;
        _scanner = scanner;
        _paths = paths;
        _logger = logger;
    }

    public async Task<ThemeRemovalResult> RemoveAsync(
        string themeId,
        CancellationToken cancellationToken = default)
    {
        var theme = await _themes.GetAsync(themeId, cancellationToken);
        if (theme is null)
        {
            return new ThemeRemovalResult(false, "主题不存在。", []);
        }

        if (theme.IsBuiltIn)
        {
            return new ThemeRemovalResult(false, "内置主题不可移除。", []);
        }

        if (!PathSafety.IsPathWithin(theme.InstallPath, _paths.ThemesDirectory))
        {
            return new ThemeRemovalResult(false, "主题安装路径异常，已安全终止。", []);
        }

        IReadOnlyList<DesktopFolder> folders;
        try
        {
            var scan = await _scanner.ScanAsync(cancellationToken);
            folders = scan.Folders;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "移除主题前无法校验图标引用。");
            return new ThemeRemovalResult(false, "无法校验桌面图标引用，请稍后重试。", []);
        }

        var referencing = folders
            .Where(folder => folder.CurrentIcon is not null &&
                             IsReferencedByTheme(folder.CurrentIcon.IconPath, theme.InstallPath))
            .Select(folder => folder.FullPath)
            .ToList();

        if (referencing.Count > 0)
        {
            return new ThemeRemovalResult(
                false,
                "仍有桌面文件夹引用该主题图标，已安全终止移除。请先恢复这些文件夹。",
                referencing);
        }

        try
        {
            var archiveRoot = Path.Combine(_paths.Root, "RemovedThemes");
            Directory.CreateDirectory(archiveRoot);

            var safeVersion = theme.Version.Replace('/', '-').Replace('\\', '-');
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
            var target = Path.Combine(archiveRoot, $"{theme.ThemeId}-{safeVersion}-{stamp}-{Guid.NewGuid():N}");

            Directory.Move(theme.InstallPath, target);
            _logger.LogInformation("主题 {ThemeId} {Version} 已归档移除：{Target}", theme.ThemeId, theme.Version, target);

            return new ThemeRemovalResult(true, null, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "移除主题失败：{ThemeId}", themeId);
            return new ThemeRemovalResult(false, "移除主题失败：" + ex.Message, []);
        }
    }

    private static bool IsReferencedByTheme(string? iconPath, string themeInstallPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath) || !PathSafety.IsLocalAbsolutePath(iconPath))
        {
            return false;
        }

        try
        {
            return PathSafety.IsPathWithin(Path.GetFullPath(iconPath), themeInstallPath);
        }
        catch (Exception)
        {
            return false;
        }
    }
}