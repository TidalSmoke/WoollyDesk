namespace WoollyDesk.Domain.Themes;

/// <summary>
/// 主题清单。分类 key → 相对图标路径，与具体分类 ID 解耦，
/// 主题可以自由选择 PNG/ICO 资产和目录结构。
/// </summary>
public sealed class ThemeManifest
{
    public string SchemaVersion { get; set; } = "1.0";

    public required string Id { get; set; }

    public required string Name { get; set; }

    public required string Version { get; set; }

    public string? Author { get; set; }

    public string? Description { get; set; }

    /// <summary>categoryKey → 主题目录内的相对路径（ICO 优先）。</summary>
    public Dictionary<string, string> Categories { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? PreviewLight { get; set; }

    public string? PreviewDark { get; set; }

    /// <summary>可选季节标签：spring / summer / autumn / winter。</summary>
    public List<string> SeasonalTags { get; set; } = [];

    /// <summary>可选节日标签，例如 spring-festival。</summary>
    public List<string> HolidayTags { get; set; } = [];
}

public sealed class InstalledTheme
{
    public override string ToString() => Name;

    public required string ThemeId { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public string? Author { get; init; }

    /// <summary>不可变版本化安装目录，例如 …\Themes\woolly-cottage\1.0.0。</summary>
    public required string InstallPath { get; init; }

    public required ThemeManifest Manifest { get; init; }

    public DateTimeOffset InstalledUtc { get; init; }

    public bool IsBuiltIn { get; init; }

    public string? PreviewLightPath { get; init; }

    public string? PreviewDarkPath { get; init; }
}