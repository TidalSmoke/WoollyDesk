using System.Text.Json;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Themes;
using WoollyDesk.Infrastructure.Persistence;

namespace WoollyDesk.Infrastructure.Themes;

public static class ThemeManifestFile
{
    public const string FileName = "theme.json";
    public const int MaxManifestBytes = 64 * 1024;

    public static ThemeManifest? TryLoad(string themeRoot, out string? error)
    {
        error = null;
        var path = Path.Combine(themeRoot, FileName);

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                error = "缺少 theme.json。";
                return null;
            }

            if (info.Length > MaxManifestBytes)
            {
                error = "theme.json 体积异常。";
                return null;
            }

            return JsonSerializer.Deserialize<ThemeManifest>(File.ReadAllBytes(path), WoollyJson.Manifest);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
    }

    public static void Save(string themeRoot, ThemeManifest manifest)
    {
        var path = Path.Combine(themeRoot, FileName);
        var json = JsonSerializer.Serialize(manifest, WoollyJson.Manifest);
        Persistence.AtomicFile.WriteAllText(path, json);
    }
}

/// <summary>主题完整性校验：ID、版本、分类映射、图标路径越界与资产有效性。</summary>
public static class ThemeValidator
{
    public static IReadOnlyList<string> Validate(ThemeManifest manifest, string themeRoot)
    {
        var errors = new List<string>();

        if (!PathSafety.IsValidThemeId(manifest.Id))
        {
            errors.Add("主题 ID 只能包含小写字母、数字、点、下划线和连字符（1-64 位）。");
        }

        if (string.IsNullOrWhiteSpace(manifest.Name) || manifest.Name.Length > 80)
        {
            errors.Add("主题名称缺失或过长。");
        }

        if (string.IsNullOrWhiteSpace(manifest.Version) || !VersionPattern.IsMatch(manifest.Version))
        {
            errors.Add("主题版本号格式无效（示例：1.0.0）。");
        }

        if (manifest.Categories.Count == 0)
        {
            errors.Add("主题未提供任何分类图标映射。");
        }

        foreach (var (key, relativePath) in manifest.Categories)
        {
            if (!CategoryCatalog.TryParse(key, out var category))
            {
                // Schema 1.1 允许携带本机尚未定义的自定义分类；名称随清单提供。
                if (!CategoryCatalog.IsValidCustomKey(key) ||
                    !manifest.CategoryNames.ContainsKey(key))
                {
                    errors.Add($"未知分类：{key}。");
                    continue;
                }
            }

            var displayKey = CategoryCatalog.TryParse(key, out var parsed)
                ? CategoryCatalog.ToKey(parsed)
                : key.Trim().ToLowerInvariant();

            if (!PathSafety.IsSafeZipEntryName(relativePath))
            {
                errors.Add($"分类 {displayKey} 的图标路径不安全。");
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(themeRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!PathSafety.IsPathWithin(fullPath, themeRoot))
            {
                errors.Add($"分类 {displayKey} 的图标路径越界。");
                continue;
            }

            if (!File.Exists(fullPath))
            {
                errors.Add($"分类 {displayKey} 的图标文件缺失。");
                continue;
            }

            var ico = IcoValidator.Inspect(fullPath);
            if (!ico.IsValid)
            {
                errors.Add($"分类 {displayKey} 的图标无效：{ico.Error}");
            }
        }

        foreach (var preview in new[] { manifest.PreviewLight, manifest.PreviewDark })
        {
            if (string.IsNullOrWhiteSpace(preview))
            {
                continue;
            }

            if (!PathSafety.IsSafeZipEntryName(preview))
            {
                errors.Add("预览图路径不安全。");
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(themeRoot, preview.Replace('/', Path.DirectorySeparatorChar)));
            if (!PathSafety.IsPathWithin(fullPath, themeRoot) || !File.Exists(fullPath))
            {
                errors.Add("预览图缺失或路径越界。");
                continue;
            }

            var png = PngValidator.Inspect(fullPath);
            if (!png.IsValid)
            {
                errors.Add($"预览图无效：{png.Error}");
            }
        }

        return errors;
    }

    private static readonly System.Text.RegularExpressions.Regex VersionPattern = new(
        "^[0-9]+(\\.[0-9]+){1,3}([-+][A-Za-z0-9.-]+)?$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);
}