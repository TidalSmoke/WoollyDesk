using System.Collections.ObjectModel;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;

namespace WoollyDesk.App.ViewModels;

public sealed record ThemeIconPreviewItem(string DisplayName, string Key, ImageSource? Image);

public sealed record PreviewSideViewModel(
    string Title,
    ImageSource? Image,
    string FolderLabel,
    string Caption,
    bool ShowFallback);

public sealed record DesktopPreviewGroup(string Title, IReadOnlyList<PreviewSideViewModel> Folders);

public partial class PreviewViewModel : PageViewModel
{
    private static readonly Brush LightCanvas = Frozen(0xF3, 0xF0, 0xEA);
    private static readonly Brush DarkCanvas = Frozen(0x2E, 0x32, 0x30);

    private readonly DesktopSession _session;
    private readonly IThemeRepository _themes;
    private readonly IconPreviewService _icons;
    private readonly IDialogService _dialogs;
    private readonly NavigationService _navigation;

    private IReadOnlyDictionary<CategoryId, string> _previewIcons = new Dictionary<CategoryId, string>();
    private bool _suppress;

    [ObservableProperty]
    private FolderOption? _selectedFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseSelectedTheme))]
    private ThemeOption? _selectedTheme;

    public bool CanUseSelectedTheme =>
        SelectedTheme is not null &&
        !string.Equals(SelectedTheme.Id, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private PreviewModeOption? _selectedMode = PreviewModeOption.All[0];

    [ObservableProperty]
    private BackgroundOption? _selectedBackground = BackgroundOption.All[0];

    [ObservableProperty]
    private double _iconSize = 96;

    [ObservableProperty]
    private string? _wallpaperPath;

    [ObservableProperty]
    private ImageSource? _wallpaperImage;

    [ObservableProperty]
    private string _folderLabel = "请选择文件夹";

    [ObservableProperty]
    private string _categoryText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWholeTheme), nameof(IsSingleFolder), nameof(IsDesktopPreview), nameof(ShowEmptyFolders))]
    private string _previewScope = "folder";

    public bool IsWholeTheme => PreviewScope == "theme";
    public bool IsSingleFolder => PreviewScope == "folder";
    public bool IsDesktopPreview => PreviewScope == "desktop";
    public bool ShowEmptyFolders => !IsWholeTheme && !HasFolders;

    [ObservableProperty]
    private Brush _canvasBackground = LightCanvas;

    [ObservableProperty]
    private Brush _canvasForeground = Frozen(0x41, 0x47, 0x44);

    [ObservableProperty]
    private bool _hasWallpaper;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyFolders))]
    private bool _hasFolders;

    [ObservableProperty]
    private bool _hasThemes;

    public PreviewViewModel(
        DesktopSession session,
        IThemeRepository themes,
        IconPreviewService icons,
        IDialogService dialogs,
        NavigationService navigation)
    {
        _session = session;
        _themes = themes;
        _icons = icons;
        _dialogs = dialogs;
        _navigation = navigation;
    }

    public override string Key => "preview";

    public override string Title => "实时预览";

    public override string Subtitle => "在应用内部模拟桌面效果，不会反复修改真实桌面";

    public override string NavGlyph => "览";

    public ObservableCollection<FolderOption> Folders { get; } = [];

    public ObservableCollection<ThemeOption> Themes { get; } = [];

    public ObservableCollection<ThemeIconPreviewItem> ThemeIcons { get; } = [];

    public ObservableCollection<PreviewSideViewModel> Sides { get; } = [];

    public ObservableCollection<DesktopPreviewGroup> DesktopGroups { get; } = [];

    public IReadOnlyList<PreviewModeOption> Modes => PreviewModeOption.All;

    public IReadOnlyList<BackgroundOption> Backgrounds => BackgroundOption.All;

    public override async Task ActivateAsync()
    {
        if (!_session.HasScanned)
        {
            await _session.ScanAsync();
        }

        RebuildOptions();
        await LoadPreviewThemeIconsAsync();
        UpdatePreview();
        UpdateThemeGrid();
        UpdateBackground();
    }

    [RelayCommand]
    private void PickWallpaper()
    {
        var path = _dialogs.PickImageFile("选择预览壁纸");
        if (path is null)
        {
            return;
        }

        WallpaperPath = path;
        WallpaperImage = _icons.LoadImage(path);

        if (WallpaperImage is null)
        {
            _dialogs.ShowError("壁纸不可用", "无法读取所选图片。");
            return;
        }

        SelectedBackground = BackgroundOption.All.First(static option => option.Key == "wallpaper");
        StatusText = "已加载自定义壁纸（仅用于预览）";
    }

    [RelayCommand]
    private void ClearWallpaper()
    {
        WallpaperPath = null;
        WallpaperImage = null;
        SelectedBackground = BackgroundOption.All[0];
        StatusText = "已恢复暖白背景";
    }

    [RelayCommand]
    private async Task UseThemeAsync()
    {
        var theme = SelectedTheme;
        if (theme is null)
        {
            return;
        }

        if (string.Equals(theme.Id, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase))
        {
            _dialogs.ShowInfo("主题", "该主题已经是当前主题。");
            return;
        }

        await RunAsync("正在切换当前主题…", async () =>
        {
            await _session.SetCurrentThemeAsync(theme.Id);
            StatusText = $"当前主题已切换为「{theme.Name}」，尚未应用到桌面";
        });
    }

    [RelayCommand]
    private void GoDesktop() => _navigation.Navigate("desktop");

    private void RebuildOptions()
    {
        _suppress = true;

        var folderId = SelectedFolder?.FolderId;
        var themeId = SelectedTheme?.Id;

        Folders.Clear();
        foreach (var folder in _session.Folders.Where(static f => f.CanApply))
        {
            Folders.Add(new FolderOption(folder.FolderId, folder.Name, folder.FullPath));
        }

        SelectedFolder = Folders.FirstOrDefault(folder => folder.FolderId == folderId)
                         ?? Folders.FirstOrDefault();

        Themes.Clear();
        foreach (var theme in _session.Themes)
        {
            Themes.Add(new ThemeOption(theme.ThemeId, theme.Name, theme.Version));
        }

        SelectedTheme = Themes.FirstOrDefault(theme => theme.Id == themeId)
                        ?? Themes.FirstOrDefault(theme =>
                            string.Equals(theme.Id, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase))
                        ?? Themes.FirstOrDefault();

        HasFolders = IsDesktopPreview ? _session.Folders.Count > 0 : Folders.Count > 0;
        HasThemes = Themes.Count > 0;

        _suppress = false;
    }

    private async Task LoadPreviewThemeIconsAsync()
    {
        var themeId = SelectedTheme?.Id ?? _session.CurrentThemeId;
        var map = new Dictionary<CategoryId, string>();

        foreach (var definition in CategoryCatalog.All)
        {
            var path = await _themes.GetIconPathAsync(themeId, definition.Key);
            if (!string.IsNullOrWhiteSpace(path))
            {
                map[definition.Id] = path;
            }
        }

        if (string.Equals(themeId, SelectedTheme?.Id ?? _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase))
        {
            _previewIcons = map;
        }
    }

    private void UpdatePreview()
    {
        Sides.Clear();
        DesktopGroups.Clear();
        if (IsDesktopPreview)
        {
            UpdateDesktopPreview();
            return;
        }

        var state = SelectedFolder is null
            ? null
            : _session.Folders.FirstOrDefault(folder => folder.FolderId == SelectedFolder.FolderId);

        if (state is null)
        {
            FolderLabel = "请选择文件夹";
            CategoryText = "暂无可预览的文件夹";
            return;
        }

        var size = (int)Math.Clamp(IconSize, 32, 256);
        FolderLabel = state.Name;

        var beforeImage = _icons.Load(state.CurrentIcon?.IconPath, size);
        var category = state.Category;
        CategoryText = category is null
            ? "尚未匹配分类（应用时会跳过）"
            : CategoryCatalog.DisplayNameOf(category.Value);

        var afterImage = category is { } value && _previewIcons.TryGetValue(value, out var iconPath)
            ? _icons.Load(iconPath, size)
            : null;

        var mode = SelectedMode?.Key ?? "after";

        if (mode is "before" or "compare")
        {
            Sides.Add(new PreviewSideViewModel(
                "应用前",
                beforeImage,
                state.Name,
                "当前桌面图标",
                beforeImage is null));
        }

        if (mode is "after" or "compare")
        {
            Sides.Add(new PreviewSideViewModel(
                "应用后",
                afterImage,
                state.Name,
                CategoryText,
                afterImage is null));
        }
    }

    private void UpdateDesktopPreview()
    {
        var states = _session.Folders;
        var size = (int)Math.Clamp(IconSize, 32, 256);
        var mode = SelectedMode?.Key ?? "after";
        if (states.Count == 0)
        {
            return;
        }

        if (mode is "before" or "compare")
        {
            DesktopGroups.Add(new("应用前", states.Select(state =>
            {
                var image = _icons.Load(state.CurrentIcon?.IconPath, size);
                return new PreviewSideViewModel("应用前", image, state.Name, string.Empty, image is null);
            }).ToList()));
        }

        if (mode is "after" or "compare")
        {
            DesktopGroups.Add(new("应用后", states.Select(state =>
            {
                var target = state.CanApply && state.Category is { } category &&
                    _previewIcons.TryGetValue(category, out var iconPath) ? iconPath : null;
                var image = _icons.Load(target ?? state.CurrentIcon?.IconPath, size);
                var caption = target is null ? "保持原样" : CategoryCatalog.DisplayNameOf(state.Category!.Value);
                return new PreviewSideViewModel("应用后", image, state.Name, caption, image is null);
            }).ToList()));
        }
    }

    private void UpdateThemeGrid()
    {
        ThemeIcons.Clear();
        var size = (int)Math.Clamp(IconSize * 0.8, 32, 128);

        foreach (var definition in CategoryCatalog.All)
        {
            var image = _previewIcons.TryGetValue(definition.Id, out var path)
                ? _icons.Load(path, size)
                : null;

            ThemeIcons.Add(new ThemeIconPreviewItem(definition.DisplayName, definition.Key, image));
        }
    }

    private void UpdateBackground()
    {
        var key = SelectedBackground?.Key ?? "light";
        CanvasBackground = key == "dark" ? DarkCanvas : LightCanvas;
        CanvasForeground = key == "dark" ? Frozen(0xED, 0xEA, 0xE4) : Frozen(0x41, 0x47, 0x44);
        HasWallpaper = key == "wallpaper" && WallpaperImage is not null;
    }

    partial void OnSelectedFolderChanged(FolderOption? value)
    {
        if (!_suppress)
        {
            UpdatePreview();
        }
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (_suppress || value is null)
        {
            return;
        }

        _ = ChangePreviewThemeAsync();
    }

    private async Task ChangePreviewThemeAsync()
    {
        await LoadPreviewThemeIconsAsync();
        UpdatePreview();
        UpdateThemeGrid();
        StatusText = $"正在预览主题「{SelectedTheme?.Name}」（尚未应用到桌面）";
    }

    partial void OnSelectedModeChanged(PreviewModeOption? value) => UpdatePreview();

    partial void OnSelectedBackgroundChanged(BackgroundOption? value) => UpdateBackground();

    partial void OnIconSizeChanged(double value)
    {
        UpdatePreview();
        UpdateThemeGrid();
    }

    partial void OnPreviewScopeChanged(string value)
    {
        HasFolders = IsDesktopPreview ? _session.Folders.Count > 0 : Folders.Count > 0;
        UpdatePreview();
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}