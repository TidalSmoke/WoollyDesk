using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Themes;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Themes;

/// <summary>
/// 从持久化主题目录读取已安装主题。磁盘布局：
/// Themes/&lt;themeId&gt;/&lt;version&gt;/theme.json + icons/...
/// 同一主题的多版本共存，读取时选择最高版本。
/// </summary>
public sealed class FileSystemThemeRepository : IThemeRepository
{
    private readonly AppPaths _paths;

    public FileSystemThemeRepository(AppPaths paths)
    {
        _paths = paths;
    }

    public Task<IReadOnlyList<InstalledTheme>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var themes = new List<InstalledTheme>();
        if (!Directory.Exists(_paths.ThemesDirectory))
        {
            return Task.FromResult<IReadOnlyList<InstalledTheme>>(themes);
        }

        foreach (var themeDirectory in Directory.EnumerateDirectories(_paths.ThemesDirectory))
        {
            foreach (var versionDirectory in Directory.EnumerateDirectories(themeDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var manifest = ThemeManifestFile.TryLoad(versionDirectory, out _);
                if (manifest is null)
                {
                    continue;
                }

                themes.Add(Build(manifest, versionDirectory));
            }
        }

        var latest = themes
            .GroupBy(static t => t.ThemeId, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.OrderByDescending(static t => ParseVersion(t.Version)).First())
            .OrderBy(static t => t.Name, StringComparer.CurrentCulture)
            .ToList();

        return Task.FromResult<IReadOnlyList<InstalledTheme>>(latest);
    }

    public async Task<InstalledTheme?> GetAsync(string themeId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return null;
        }

        var themes = await ListAsync(cancellationToken);
        return themes.FirstOrDefault(t => string.Equals(t.ThemeId, themeId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<string?> GetIconPathAsync(
        string themeId,
        string categoryKey,
        CancellationToken cancellationToken = default)
    {
        var theme = await GetAsync(themeId, cancellationToken);
        if (theme is null || !CategoryCatalog.TryParse(categoryKey, out var category))
        {
            return null;
        }

        var canonical = CategoryCatalog.ToKey(category);
        var relative = theme.Manifest.Categories
            .Where(kv => CategoryCatalog.TryParse(kv.Key, out var parsed) && parsed == category)
            .Select(static kv => kv.Value)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(relative) &&
            !theme.Manifest.Categories.TryGetValue(canonical, out relative))
        {
            return null;
        }

        if (!PathSafety.IsSafeZipEntryName(relative))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(
            Path.Combine(theme.InstallPath, relative.Replace('/', Path.DirectorySeparatorChar)));

        if (!PathSafety.IsPathWithin(fullPath, theme.InstallPath) || !File.Exists(fullPath))
        {
            return null;
        }

        return fullPath;
    }

    public static InstalledTheme Build(ThemeManifest manifest, string installPath)
    {
        installPath = Path.GetFullPath(installPath);

        string? ResolvePreview(string? relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || !PathSafety.IsSafeZipEntryName(relative))
            {
                return null;
            }

            var full = Path.GetFullPath(
                Path.Combine(installPath, relative.Replace('/', Path.DirectorySeparatorChar)));

            return PathSafety.IsPathWithin(full, installPath) && File.Exists(full) ? full : null;
        }

        return new InstalledTheme
        {
            ThemeId = manifest.Id,
            Name = manifest.Name,
            Version = manifest.Version,
            Author = manifest.Author,
            InstallPath = installPath,
            Manifest = manifest,
            InstalledUtc = SafeInstallTime(installPath),
            IsBuiltIn = BuiltInThemes.Contains(manifest.Id),
            PreviewLightPath = ResolvePreview(manifest.PreviewLight),
            PreviewDarkPath = ResolvePreview(manifest.PreviewDark),
        };
    }

    private static DateTimeOffset SafeInstallTime(string installPath)
    {
        try
        {
            return new DateTimeOffset(Directory.GetLastWriteTimeUtc(installPath), TimeSpan.Zero);
        }
        catch (Exception)
        {
            return DateTimeOffset.MinValue;
        }
    }

    private static Version ParseVersion(string version) =>
        Version.TryParse(version, out var parsed) ? parsed : new Version(0, 0);
}

public static class BuiltInThemes
{
    public const string WoollyCottage = "woolly-cottage";
    public const string XiaoShenBlueWhale = "xiaoshen-blue-whale";

    public static IReadOnlyList<string> Ids { get; } = Array.AsReadOnly(new[] { WoollyCottage, XiaoShenBlueWhale });

    public static bool Contains(string themeId) => Ids.Contains(themeId, StringComparer.OrdinalIgnoreCase);
}