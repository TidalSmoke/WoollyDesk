using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Domain.Creator;

public enum IconQualitySeverity
{
    Info,
    Suggestion,
    Warning,
    Error,
}

public sealed record IconQualityIssue(string Code, IconQualitySeverity Severity, string Message);

public sealed record PixelBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left + 1;

    public int Height => Bottom - Top + 1;
}

/// <summary>实际像素分析结果；不能可靠判断的项目使用“疑似”措辞。</summary>
public sealed record IconQualityReport(
    int Width,
    int Height,
    bool HasAlpha,
    double TransparentRatio,
    double OpaqueRatio,
    double SemiTransparentRatio,
    bool IsLowResolution,
    PixelBounds? SubjectBounds,
    double SubjectOffsetX,
    double SubjectOffsetY,
    double EdgeMarginRatio,
    List<IconQualityIssue> Issues)
{
    public bool CanUse => Issues.All(static issue => issue.Severity != IconQualitySeverity.Error);
}

/// <summary>图像标准化参数；目标始终为 RGBA 透明画布。</summary>
public sealed record ImageNormalizationOptions(
    int CanvasSize = 1024,
    double PaddingRatio = 0.08,
    double Scale = 1.0,
    double OffsetX = 0,
    double OffsetY = 0,
    byte AlphaThreshold = 4)
{
    public static ImageNormalizationOptions Default { get; } = new();
}

public sealed record IcoEncodeResult(
    bool Success,
    string? Error,
    IReadOnlyList<int> Sizes);

/// <summary>草稿中的一个分类素材；路径全部相对草稿目录。</summary>
public sealed record CreatorDraftAsset(
    string CategoryKey,
    string SourceRelativePath,
    string ProcessedPngRelativePath,
    string IcoRelativePath,
    string SourceFileName,
    IconQualityReport Quality);

public sealed class CreatorDraft
{
    public string DraftId { get; set; } = Guid.NewGuid().ToString("N");

    public string ThemeId { get; set; } = "my-theme";

    public string Name { get; set; } = "我的主题";

    public string Version { get; set; } = "1.0.0";

    public string? Author { get; set; }

    public string? Description { get; set; }

    public List<string> SeasonalTags { get; set; } = [];

    public List<string> HolidayTags { get; set; } = [];

    public Dictionary<string, CreatorDraftAsset> Categories { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool HasAnyCategory => Categories.Count > 0;
}

public sealed record CreatorDraftSummary(
    string DraftId,
    string ThemeId,
    string Name,
    int CategoryCount,
    DateTimeOffset UpdatedUtc);

public sealed record CreatorPackageResult(
    bool Success,
    string? ZipPath,
    string? Error,
    IReadOnlyList<string> Warnings);

/// <summary>导入草稿的分类素材结果；失败时保留原槽位不变。</summary>
public sealed record CreatorAssetResult(
    bool Success,
    string? Error,
    CategoryId? Category,
    CreatorDraftAsset? Asset);

public sealed record CategoryRecommendation(CategoryId? Category, string Reason);