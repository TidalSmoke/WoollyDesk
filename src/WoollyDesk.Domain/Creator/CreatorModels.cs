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

/// <summary>
/// 保守的透明边缘清理参数。只处理与透明背景相连的低 alpha/疑似白色或黑色边缘，
/// 不全局删除白色或浅色主体。
/// </summary>
public sealed record EdgeCleanupOptions(
    bool Enabled = true,
    double Strength = 0.35,
    byte AlphaCutoff = 96,
    byte WhiteThreshold = 235,
    byte BlackThreshold = 20)
{
    public static EdgeCleanupOptions Default { get; } = new();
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
    IconQualityReport Quality)
{
    public ImageNormalizationOptions Normalization { get; init; } = ImageNormalizationOptions.Default;

    public EdgeCleanupOptions EdgeCleanup { get; init; } = EdgeCleanupOptions.Default;

    /// <summary>
    /// 手动画笔的不可变底图（标准化结果副本）。为空表示尚未启用手绘画笔。
    /// </summary>
    public string? BrushBaseRelativePath { get; init; }

    /// <summary>手动画笔蒙版：0 表示完全擦除，255 表示保留；只位于草稿目录。</summary>
    public string? BrushMaskRelativePath { get; init; }
}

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

    public CreatorDraft Clone() => new()
    {
        DraftId = DraftId,
        ThemeId = ThemeId,
        Name = Name,
        Version = Version,
        Author = Author,
        Description = Description,
        SeasonalTags = [.. SeasonalTags],
        HolidayTags = [.. HolidayTags],
        Categories = Categories.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value with
            {
                Quality = pair.Value.Quality with
                {
                    Issues = [.. pair.Value.Quality.Issues],
                },
            },
            StringComparer.OrdinalIgnoreCase),
        UpdatedUtc = UpdatedUtc,
    };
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

/// <summary>手绘画笔会话：底图保持不可变，蒙版可反复修改。</summary>
public sealed record BrushSessionResult(
    bool Success,
    string? Error,
    string? BasePngPath,
    string? MaskPngPath,
    byte[]? Mask,
    int Width,
    int Height);

/// <summary>个人图标库条目；资源为应用私有目录中的独立副本，不引用草稿或主题。</summary>
public sealed record PersonalIconEntry(
    string IconId,
    string Name,
    string CategoryKey,
    string PngRelativePath,
    string IcoRelativePath,
    string SourceFileName,
    DateTimeOffset CreatedUtc)
{
    public override string ToString() => Name;
}

public sealed record PersonalIconResult(
    bool Success,
    string? Error,
    PersonalIconEntry? Entry);