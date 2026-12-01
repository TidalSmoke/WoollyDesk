using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using CommunityToolkit.Mvvm.ComponentModel;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.App.ViewModels;

public sealed partial class FolderItemViewModel : ObservableObject
{
    private readonly IconPreviewService _icons;
    private readonly IReadOnlyDictionary<CategoryId, string> _themeIcons;
    private readonly Func<FolderItemViewModel, Task> _saveCategory;

    public FolderItemViewModel(
        DesktopFolderState state,
        IconPreviewService icons,
        IReadOnlyDictionary<CategoryId, string> themeIcons,
        Func<FolderItemViewModel, Task> saveCategory)
    {
        _icons = icons;
        _themeIcons = themeIcons;
        _saveCategory = saveCategory;

        FolderId = state.FolderId;
        Name = state.Name;
        FullPath = state.FullPath;
        Identity = state.Identity;
        CanApply = state.CanApply;
        Initial = string.IsNullOrEmpty(state.Name) ? "?" : state.Name[..1].ToUpperInvariant();
        HasCurrentIcon = state.CurrentIcon is not null;
        CurrentIconText = state.CurrentIcon?.IconPath ?? "Windows 默认图标";

        SkipReason = state.Access switch
        {
            FolderAccessState.ReparsePoint => "联接 / 符号链接",
            FolderAccessState.AccessDenied => "无访问权限",
            FolderAccessState.Missing => "文件夹不存在",
            _ => null,
        };

        StatusText = !state.CanApply
            ? "已跳过"
            : state.UsesCurrentThemeIcon
                ? "主题图标已应用"
                : state.CurrentIcon is not null
                    ? "已自定义图标"
                    : "默认图标";

        StatusBrush = state.CanApply
            ? state.UsesCurrentThemeIcon
                ? DisplayPalette.ForItemState(Domain.Transactions.TransactionItemState.Applied)
                : new SolidColorBrush(Color.FromRgb(0x6F, 0x76, 0x72))
            : new SolidColorBrush(Color.FromRgb(0xA2, 0x57, 0x57));

        _selectedCategory = CategoryOption.For(state.Category);
        RefreshPreview();
    }

    public string FolderId { get; }

    public string Name { get; }

    public string FullPath { get; }

    public string Initial { get; }

    public string CurrentIconText { get; }

    public string StatusText { get; }

    public Brush StatusBrush { get; }

    public bool CanApply { get; }

    public bool HasCurrentIcon { get; }

    public string? SkipReason { get; }

    public string DetailText => SkipReason ?? CurrentIconText;

    public FolderIdentity? Identity { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private CategoryOption? _selectedCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private ImageSource? _previewImage;

    [ObservableProperty]
    private bool _isSaving;

    public bool HasPreview => PreviewImage is not null;

    public void RefreshPreview()
    {
        var path = SelectedCategory?.Id is { } category &&
                   _themeIcons.TryGetValue(category, out var iconPath)
            ? iconPath
            : null;

        PreviewImage = _icons.Load(path, 96);
    }

    partial void OnSelectedCategoryChanged(CategoryOption? value)
    {
        RefreshPreview();
        _ = _saveCategory(this);
    }
}