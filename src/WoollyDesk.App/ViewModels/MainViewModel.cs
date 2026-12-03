using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;

namespace WoollyDesk.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DesktopSession _session;
    private readonly Dictionary<string, PageViewModel> _pages;

    [ObservableProperty]
    private PageViewModel? _currentPage;

    [ObservableProperty]
    private string _themeName = "未安装主题";

    [ObservableProperty]
    private string _desktopPath = string.Empty;

    [ObservableProperty]
    private bool _isReady;

    public MainViewModel(
        OverviewViewModel overview,
        DesktopViewModel desktop,
        AiMatchViewModel aiMatch,
        ThemeCenterViewModel themeCenter,
        CreatorStudioViewModel creator,
        PreviewViewModel preview,
        HistoryViewModel history,
        SettingsViewModel settings,
        DesktopSession session,
        NavigationService navigation,
        IEnumerable<DesktopWidget> widgets)
    {
        _session = session;
        Pages = [overview, desktop, aiMatch, themeCenter, creator, preview, history, settings];
        _pages = Pages.ToDictionary(static page => page.Key, StringComparer.OrdinalIgnoreCase);
        _currentPage = overview;

        Widgets = widgets.ToArray();
        navigation.NavigationRequested += NavigateTo;
        _session.Changed += (_, _) => UpdateHeader();
        UpdateHeader();
    }

    public ObservableCollection<PageViewModel> Pages { get; }

    public IReadOnlyList<DesktopWidget> Widgets { get; }

    public string AppVersionText =>
        "V" + (typeof(MainViewModel).Assembly.GetName().Version?.ToString(2) ?? "0.0");

    public async Task InitializeAsync()
    {
        try
        {
            await _session.InitializeAsync();

            // 启动时自动执行一次只读扫描，不修改任何文件。
            await _session.ScanAsync();

            UpdateHeader();
            IsReady = true;

            if (CurrentPage is not null)
            {
                await CurrentPage.ActivateAsync();
            }
        }
        catch (Exception)
        {
            ThemeName = "初始化失败";
            IsReady = true;
        }
    }

    private void NavigateTo(string pageKey)
    {
        if (_pages.TryGetValue(pageKey, out var page))
        {
            CurrentPage = page;
        }
    }

    partial void OnCurrentPageChanged(PageViewModel? value)
    {
        if (value is not null)
        {
            _ = ActivatePageAsync(value);
        }
    }

    private static async Task ActivatePageAsync(PageViewModel page)
    {
        try
        {
            await page.ActivateAsync();
        }
        catch (Exception)
        {
            // 页面激活失败不应导致应用崩溃；页面自身会显示状态。
        }
    }

    private void UpdateHeader()
    {
        ThemeName = _session.CurrentTheme?.Name ?? "未安装主题";
        DesktopPath = _session.Snapshot?.DesktopPath ?? string.Empty;
    }
}