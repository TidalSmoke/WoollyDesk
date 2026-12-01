using System.Text.Json;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Themes;
using WoollyDesk.Infrastructure.Persistence;

namespace WoollyDesk.Infrastructure.Themes;

/// <summary>
/// 兼容资源包原始结构（icon_manifest.json 数组）：
/// 若主题包没有 theme.json，则根据分类名称与图标路径生成标准清单。
/// </summary>
public static class LegacyIconManifestAdapter
{
    public const string FileName = "icon_manifest.json";
    private const int MaxBytes = 256 * 1024;

    public static ThemeManifest? TryCreate(string themeRoot, string fallbackName)
    {
        var path = Path.Combine(themeRoot, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (new FileInfo(path).Length > MaxBytes)
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object ||
                    !element.TryGetProperty("category", out var categoryElement) ||
                    !element.TryGetProperty("ico", out var icoElement))
                {
                    continue;
                }

                var categoryText = categoryElement.GetString();
                var ico = icoElement.GetString();

                if (categoryText is null || ico is null ||
                    !CategoryCatalog.TryParse(categoryText, out var category) ||
                    !PathSafety.IsSafeZipEntryName(ico))
                {
                    continue;
                }

                var relative = ico.Replace('\\', '/');
                var full = Path.GetFullPath(Path.Combine(themeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!PathSafety.IsPathWithin(full, themeRoot) || !File.Exists(full))
                {
                    continue;
                }

                categories[CategoryCatalog.ToKey(category)] = relative;
            }

            if (categories.Count == 0)
            {
                return null;
            }

            var manifest = new ThemeManifest
            {
                SchemaVersion = "1.0",
                Id = DeriveId(fallbackName),
                Name = string.IsNullOrWhiteSpace(fallbackName) ? "导入主题" : fallbackName,
                Version = "1.0.0",
                Categories = categories,
            };

            var light = Path.Combine(themeRoot, "Previews", "light.png");
            var dark = Path.Combine(themeRoot, "Previews", "dark.png");
            if (File.Exists(light))
            {
                manifest.PreviewLight = "Previews/light.png";
            }

            if (File.Exists(dark))
            {
                manifest.PreviewDark = "Previews/dark.png";
            }

            return manifest;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string DeriveId(string fallbackName)
    {
        var builder = new System.Text.StringBuilder(48);
        foreach (var ch in fallbackName.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
            else if (ch is '-' or '_' or '.' or ' ')
            {
                if (builder.Length > 0 && builder[^1] != '-')
                {
                    builder.Append('-');
                }
            }

            if (builder.Length >= 40)
            {
                break;
            }
        }

        var id = builder.ToString().Trim('-', '.');
        if (id.Length == 0 || !char.IsAsciiLetterOrDigit(id[0]))
        {
            id = "imported-" + Guid.NewGuid().ToString("N")[..8];
        }

        return id;
    }
}