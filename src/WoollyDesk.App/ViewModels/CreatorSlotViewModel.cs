using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WoollyDesk.App.Services;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;

namespace WoollyDesk.App.ViewModels;

public partial class CreatorSlotViewModel : ObservableObject
{
    private readonly IconPreviewService _icons;

    public CreatorSlotViewModel(CategoryId category, string slotNumber, IconPreviewService icons)
    {
        Category = category;
        Key = CategoryCatalog.ToKey(category);
        DisplayName = CategoryCatalog.DisplayNameOf(category);
        IconFileName = CategoryCatalog.IconFileName(category);
        SlotNumber = slotNumber;
        _icons = icons;
    }

    public CategoryId Category { get; }

    public string Key { get; }

    public string DisplayName { get; }

    public string IconFileName { get; }

    public string SlotNumber { get; }

    [ObservableProperty]
    private string _sourceName = "未导入";

    [ObservableProperty]
    private string _qualityText = "—";

    [ObservableProperty]
    private bool _hasAsset;

    [ObservableProperty]
    private ImageSource? _preview;

    public CreatorDraftAsset? Asset { get; private set; }

    public string? ProcessedPngPath { get; private set; }

    public string? IcoPath { get; private set; }

    public void Apply(CreatorDraftAsset? asset, string? icoPath, string? processedPngPath)
    {
        Asset = asset;
        IcoPath = icoPath;
        ProcessedPngPath = processedPngPath;
        HasAsset = asset is not null;
        SourceName = asset?.SourceFileName ?? "未导入";
        Preview = asset is null ? null : _icons.Load(icoPath, 64);

        if (asset is null)
        {
            QualityText = "—";
            return;
        }

        var errors = asset.Quality.Issues.Count(static issue => issue.Severity == IconQualitySeverity.Error);
        var warnings = asset.Quality.Issues.Count(static issue => issue.Severity == IconQualitySeverity.Warning);
        QualityText = errors > 0
            ? "错误"
            : warnings > 0
                ? $"{warnings} 项警告"
                : "质量良好";
    }
}