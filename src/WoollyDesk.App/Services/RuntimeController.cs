using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.Seasons;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Seasons;
using Forms = System.Windows.Forms;

namespace WoollyDesk.App.Services;

/// <summary>
/// 程序运行机制：托盘、开机启动、关闭行为与低频季节检查。
/// 所有设置默认关闭；只有用户显式开启才会常驻或写入 Run 键。
/// </summary>
public sealed class RuntimeController : IDisposable
{
    private readonly DesktopSession _session;
    private readonly SeasonThemeService _season;
    private readonly IAppSettingsRepository _settings;
    private readonly IAutoStartService _autoStart;
    private readonly IDialogService _dialogs;
    private readonly ILogger<RuntimeController> _logger;

    private MainWindow? _window;
    private Forms.NotifyIcon? _tray;
    private Icon? _trayIcon;
    private Forms.ToolStripMenuItem? _pauseItem;
    private Forms.ToolStripMenuItem? _themeMenu;
    private DispatcherTimer? _timer;
    private bool _exiting;
    private bool _seasonPaused;
    private bool _trayHintShown;

    public RuntimeController(
        DesktopSession session,
        SeasonThemeService season,
        IAppSettingsRepository settings,
        IAutoStartService autoStart,
        IDialogService dialogs,
        ILogger<RuntimeController> logger)
    {
        _session = session;
        _season = season;
        _settings = settings;
        _autoStart = autoStart;
        _dialogs = dialogs;
        _logger = logger;
    }

    public bool TrayEnabled { get; private set; }

    public bool AutoStartEnabled { get; private set; }

    public bool ShouldHideOnClose => TrayEnabled && !_exiting;

    public void AttachWindow(MainWindow window) => _window = window;

    public async Task InitializeAsync()
    {
        TrayEnabled = string.Equals(
            await _settings.GetAsync(AppSettingKeys.TrayEnabled),
            "1",
            StringComparison.Ordinal);

        var autoStartRequested = string.Equals(
            await _settings.GetAsync(AppSettingKeys.LaunchAtStartup),
            "1",
            StringComparison.Ordinal);

        var launchCommand = BuildLaunchCommand();

        if (autoStartRequested && launchCommand is not null)
        {
            if (!_autoStart.TrySetEnabled(true, launchCommand))
            {
                await _settings.SetAsync(AppSettingKeys.LaunchAtStartup, "0");
                autoStartRequested = false;
            }
        }
        else if (!autoStartRequested && _autoStart.IsEnabled())
        {
            _autoStart.TrySetEnabled(false, launchCommand ?? string.Empty);
        }

        AutoStartEnabled = autoStartRequested && _autoStart.IsEnabled();
        _seasonPaused = await _season.IsPausedAsync();

        if (TrayEnabled)
        {
            CreateTray();
        }

        StartTimer();

        await CheckSeasonAsync(startup: true);
    }

    public async Task<bool> SetTrayEnabledAsync(bool enabled)
    {
        TrayEnabled = enabled;
        await _settings.SetAsync(AppSettingKeys.TrayEnabled, enabled ? "1" : "0");

        if (enabled)
        {
            CreateTray();
            Notify("托盘模式已启用", "关闭主窗口时程序会最小化到托盘。");
        }
        else
        {
            DisposeTray();
            ShowMainWindow();
        }

        return true;
    }

    public async Task<bool> SetLaunchAtStartupAsync(bool enabled)
    {
        var launchCommand = BuildLaunchCommand();

        if (enabled && (launchCommand is null || !_autoStart.TrySetEnabled(true, launchCommand)))
        {
            AutoStartEnabled = false;
            return false;
        }

        if (!enabled)
        {
            _autoStart.TrySetEnabled(false, launchCommand ?? string.Empty);
        }

        AutoStartEnabled = enabled;
        await _settings.SetAsync(AppSettingKeys.LaunchAtStartup, enabled ? "1" : "0");
        return true;
    }

    public void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    public void PrepareForExit()
    {
        _exiting = true;
        _timer?.Stop();
        DisposeTray();
    }

    public void NotifyHiddenToTray()
    {
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            Notify("绒绒桌面仍在运行", "双击托盘图标可重新打开主界面。");
        }
    }

    public void ExitApplication()
    {
        // OnMainWindowClose 会退出应用并释放托盘。直接 Shutdown 会忽略
        // Closing 的取消请求，导致便签保存失败时无法返回编辑。
        _exiting = true;
        try
        {
            _window?.Close();
        }
        finally
        {
            _exiting = false;
        }
    }

    private void CreateTray()
    {
        if (_tray is not null)
        {
            return;
        }

        try
        {
            _trayIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty);
            _trayIcon ??= SystemIcons.Application;

            var menu = new Forms.ContextMenuStrip();

            var openItem = new Forms.ToolStripMenuItem("打开主界面");
            openItem.Click += (_, _) => ShowMainWindow();
            menu.Items.Add(openItem);

            _themeMenu = new Forms.ToolStripMenuItem("切换主题");
            _themeMenu.DropDownOpening += (_, _) => BuildThemeMenu();
            menu.Items.Add(_themeMenu);

            menu.Items.Add(new Forms.ToolStripSeparator());

            _pauseItem = new Forms.ToolStripMenuItem("暂停季节主题切换")
            {
                CheckOnClick = false,
                Checked = _seasonPaused,
            };
            _pauseItem.Click += async (_, _) => await ToggleSeasonPauseAsync();
            menu.Items.Add(_pauseItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            var exitItem = new Forms.ToolStripMenuItem("退出");
            exitItem.Click += (_, _) => ExitApplication();
            menu.Items.Add(exitItem);

            _tray = new Forms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = "绒绒桌面 WoollyDesk",
                Visible = true,
                ContextMenuStrip = menu,
            };
            _tray.DoubleClick += (_, _) => ShowMainWindow();

            BuildThemeMenu();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建托盘图标失败。");
            TrayEnabled = false;
        }
    }

    private void BuildThemeMenu()
    {
        if (_themeMenu is null)
        {
            return;
        }

        _themeMenu.DropDownItems.Clear();

        if (_session.Themes.Count == 0)
        {
            _themeMenu.DropDownItems.Add(new Forms.ToolStripMenuItem("无可用主题") { Enabled = false });
            return;
        }

        foreach (var theme in _session.Themes)
        {
            var item = new Forms.ToolStripMenuItem(theme.Name)
            {
                Checked = string.Equals(theme.ThemeId, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase),
            };

            var themeId = theme.ThemeId;
            var themeName = theme.Name;
            item.Click += async (_, _) =>
            {
                try
                {
                    await _session.SetCurrentThemeAsync(themeId);
                    Notify("主题已切换", $"当前主题：{themeName}。请到桌面管理页应用图标。");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "托盘切换主题失败。");
                }
            };

            _themeMenu.DropDownItems.Add(item);
        }
    }

    private async Task ToggleSeasonPauseAsync()
    {
        try
        {
            // 以持久化状态为准，避免设置页修改后托盘菜单缓存过期。
            var current = await _season.IsPausedAsync();
            _seasonPaused = !current;
            await _season.SetPausedAsync(_seasonPaused);

            if (_pauseItem is not null)
            {
                _pauseItem.Checked = _seasonPaused;
            }

            Notify(
                "季节主题",
                _seasonPaused ? "已暂停自动切换。" : "已恢复季节主题切换。");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "切换季节暂停状态失败。");
        }
    }

    private void StartTimer()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(30),
        };
        _timer.Tick += async (_, _) => await CheckSeasonAsync(startup: false);
        _timer.Start();
    }

    private async Task CheckSeasonAsync(bool startup)
    {
        try
        {
            var check = await _season.CheckStartupAsync();

            if (check.ShouldAutoApply)
            {
                var result = await _season.ApplyAsync(check.Evaluation, applyToDesktop: true);
                Notify("季节主题", result.Message);
                return;
            }

            if (!check.ShouldPrompt)
            {
                return;
            }

            var seasonName = check.Evaluation.Season is { } season
                ? SeasonCalendar.DisplayName(season.Season)
                : "今天";
            var target = check.Evaluation.TargetThemeName ?? "目标主题";

            if (startup)
            {
                var confirmed = _dialogs.Confirm(
                    "季节主题切换",
                    $"{seasonName}已到，根据规则建议使用「{target}」。\n" +
                    $"原因：{check.Evaluation.Reason}\n\n" +
                    "切换后会应用到已匹配分类的文件夹；未匹配的文件夹保持不变。\n是否切换？");

                if (confirmed)
                {
                    var result = await _season.ApplyAsync(check.Evaluation, applyToDesktop: true);
                    _dialogs.ShowInfo("季节主题", result.Message);
                }

                await _season.MarkPromptedAsync(check.Evaluation.Date);
            }
            else if (TrayEnabled)
            {
                Notify("季节主题建议", $"{seasonName}建议使用「{target}」。可在设置中改为自动切换。");
                await _season.MarkPromptedAsync(check.Evaluation.Date);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "季节主题检查失败。");
        }
    }

    private static string? BuildLaunchCommand()
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return null;
        }

        // dotnet run 时 ProcessPath 是 dotnet.exe，需要同时写入入口程序集。
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entry = Assembly.GetEntryAssembly()?.Location;
            return string.IsNullOrWhiteSpace(entry)
                ? null
                : $"\"{executable}\" \"{entry}\"";
        }

        return $"\"{executable}\"";
    }

    private void Notify(string title, string message)
    {
        try
        {
            _tray?.ShowBalloonTip(3000, title, message, Forms.ToolTipIcon.Info);
        }
        catch (Exception)
        {
            // 托盘气泡失败不影响主流程。
        }
    }

    private void DisposeTray()
    {
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }

        _trayIcon?.Dispose();
        _trayIcon = null;
        _themeMenu = null;
        _pauseItem = null;
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer = null;
        DisposeTray();
    }
}