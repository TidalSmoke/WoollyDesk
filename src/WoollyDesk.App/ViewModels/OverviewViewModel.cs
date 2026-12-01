using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.History;

namespace WoollyDesk.App.ViewModels;

public partial class OverviewViewModel : PageViewModel
{
    private readonly DesktopSession _session;
    private readonly HistoryService _history;
    private readonly IconPreviewService _icons;
    private readonly NavigationService _navigation;

    [ObservableProperty]
    private int _folderCount;

    [ObservableProperty]
    private int _appliedCount;

    [ObservableProperty]
    private int _matchedCount;

    [ObservableProperty]
    private int _pendingCount;

    [ObservableProperty]
    private string _lastScanText = "尚未扫描";

    [ObservableProperty]
    private string _desktopPath = string.Empty;

    [ObservableProperty]
    private string _themeName = "未安装主题";

    [ObservableProperty]
    private string _themeMeta = string.Empty;

    [ObservableProperty]
    private ImageSource? _themePreview;

    [ObservableProperty]
    private bool _hasRecent;

    public OverviewViewModel(
        DesktopSession session,
        HistoryService history,
        IconPreviewService icons,
        NavigationService navigation)
    {
        _session = session;
        _history = history;
        _icons = icons;
        _navigation = navigation;
    }

    public override string Key => "overview";

    public override string Title => "概览";

    public override string Subtitle => "桌面文件夹、当前主题与最近操作一览";

    public override string NavGlyph => "概";

    public ObservableCollection<HistoryEntryItemViewModel> Recent { get; } = [];

    public override async Task ActivateAsync()
    {
        if (!_session.HasScanned)
        {
            await ScanCoreAsync();
        }

        await RefreshAsync();
    }

    [RelayCommand]
    private Task ScanAsync() => ScanCoreAsync();

    [RelayCommand]
    private void GoThemes() => _navigation.Navigate("themes");

    [RelayCommand]
    private void GoDesktop() => _navigation.Navigate("desktop");

    [RelayCommand]
    private void GoHistory() => _navigation.Navigate("history");

    private Task ScanCoreAsync() =>
        RunAsync("正在只读扫描桌面…", async () =>
        {
            await _session.ScanAsync();
            await RefreshAsync();
            StatusText = $"扫描完成 · {FolderCount} 个文件夹";
        });

    private async Task RefreshAsync()
    {
        var snapshot = _session.Snapshot;
        if (snapshot is not null)
        {
            FolderCount = snapshot.Folders.Count;
            AppliedCount = snapshot.AppliedCount;
            MatchedCount = snapshot.MatchedCount;
            PendingCount = snapshot.PendingCount;
            LastScanText = $"上次扫描 · {snapshot.ScannedAtUtc.ToLocalTime():MM-dd HH:mm}";
            DesktopPath = snapshot.DesktopPath;
        }

        var theme = _session.CurrentTheme;
        ThemeName = theme?.Name ?? "未安装主题";
        ThemeMeta = theme is null
            ? string.Empty
            : $"v{theme.Version} · {theme.Author ?? "未知作者"} · {theme.Manifest.Categories.Count} 个分类";
        ThemePreview = _icons.LoadImage(theme?.PreviewLightPath ?? theme?.PreviewDarkPath);

        Recent.Clear();
        var entries = await _history.GetRecentAsync(4);
        foreach (var entry in entries)
        {
            Recent.Add(new HistoryEntryItemViewModel(entry));
        }

        HasRecent = Recent.Count > 0;
    }
}