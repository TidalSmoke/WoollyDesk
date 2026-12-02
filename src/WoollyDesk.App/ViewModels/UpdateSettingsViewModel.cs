using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Updates;
using WoollyDesk.Domain.Updates;

namespace WoollyDesk.App.ViewModels;

/// <summary>设置页的更新检查卡片。检查结果只读展示，下载与安装交给浏览器。</summary>
public partial class UpdateSettingsViewModel : ObservableObject
{
    private static readonly Regex MarkdownLinkPattern = new(
        @"\[([^\]]+)\]\([^)]+\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly UpdateCheckService _updates;
    private readonly IDialogService _dialogs;

    private string? _releasePageUrl;
    private string? _installerUrl;
    private bool _suppressStartupSave;

    [ObservableProperty]
    private string _currentVersionText = string.Empty;

    [ObservableProperty]
    private string _latestVersionText = string.Empty;

    [ObservableProperty]
    private string _statusText = "尚未检查更新。";

    [ObservableProperty]
    private string _releaseNotesPreview = string.Empty;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _hasUpdate;

    [ObservableProperty]
    private bool _hasNotes;

    [ObservableProperty]
    private bool _canOpenRelease;

    [ObservableProperty]
    private bool _canDownloadInstaller;

    [ObservableProperty]
    private bool _checkOnStartup = true;

    public UpdateSettingsViewModel(UpdateCheckService updates, IDialogService dialogs)
    {
        _updates = updates;
        _dialogs = dialogs;
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        CurrentVersionText = $"当前版本 v{_updates.CurrentVersion}";

        _suppressStartupSave = true;
        CheckOnStartup = await _updates.IsStartupCheckEnabledAsync(cancellationToken);
        _suppressStartupSave = false;

        if (_updates.LastResult is { } result)
        {
            Apply(result);
        }
        else
        {
            StatusText = "尚未检查更新。";
        }
    }

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (IsChecking)
        {
            return;
        }

        IsChecking = true;
        StatusText = "正在检查更新…";

        try
        {
            Apply(await _updates.CheckNowAsync());
        }
        catch (OperationCanceledException)
        {
            StatusText = "检查已取消。";
        }
        catch (Exception ex)
        {
            StatusText = "检查失败：" + ex.Message;
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        if (!UpdateLinkLauncher.TryOpen(_releasePageUrl, out var error))
        {
            _dialogs.ShowError("打开更新页面", error ?? "链接不可用。");
        }
    }

    [RelayCommand]
    private void OpenInstaller()
    {
        if (!UpdateLinkLauncher.TryOpen(_installerUrl, out var error))
        {
            _dialogs.ShowError("下载更新", error ?? "安装包链接不可用。");
        }
    }

    partial void OnCheckOnStartupChanged(bool value)
    {
        if (_suppressStartupSave)
        {
            return;
        }

        _ = PersistStartupSettingAsync(value);
    }

    private async Task PersistStartupSettingAsync(bool enabled)
    {
        try
        {
            await _updates.SetStartupCheckEnabledAsync(enabled);
            StatusText = enabled ? "已开启启动时自动检查更新。" : "已关闭启动时自动检查更新。";
        }
        catch (Exception ex)
        {
            StatusText = "保存更新设置失败：" + ex.Message;
        }
    }

    private void Apply(UpdateCheckResult result)
    {
        CurrentVersionText = $"当前版本 v{result.CurrentVersion}";
        HasUpdate = result.HasUpdate;
        StatusText = result.Message;

        var release = result.Release;
        _releasePageUrl = release?.ReleasePageUrl;
        _installerUrl = release?.InstallerUrl;

        CanOpenRelease = !string.IsNullOrWhiteSpace(_releasePageUrl);
        CanDownloadInstaller = HasUpdate && !string.IsNullOrWhiteSpace(_installerUrl);

        if (release is null)
        {
            LatestVersionText = string.Empty;
            ReleaseNotesPreview = string.Empty;
            HasNotes = false;
            return;
        }

        LatestVersionText = release.PublishedAtUtc is { } published
            ? $"最新版本 v{release.VersionText} · {published.ToLocalTime():yyyy-MM-dd}"
            : $"最新版本 v{release.VersionText}";

        ReleaseNotesPreview = HasUpdate ? BuildNotesPreview(release.Notes) : string.Empty;
        HasNotes = ReleaseNotesPreview.Length > 0;
    }

    private static string BuildNotesPreview(string notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return string.Empty;
        }

        var lines = notes
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n')
            .Select(CleanMarkdownLine)
            .Where(static line => line.Length > 0)
            .Take(6)
            .ToArray();

        var preview = string.Join(" · ", lines);
        return preview.Length <= 360 ? preview : preview[..360] + "…";
    }

    private static string CleanMarkdownLine(string raw)
    {
        var line = raw.Trim();

        // 跳过表格、代码块、引用与纯分隔线，避免把 GitHub 的 Markdown 表格原样塞进卡片。
        if (line.Length == 0 ||
            line.StartsWith('#') ||
            line.StartsWith('|') ||
            line.StartsWith("```", StringComparison.Ordinal) ||
            line.StartsWith('>') ||
            line.StartsWith("![", StringComparison.Ordinal) ||
            line.All(static character => character is '-' or ':' or ' ' or '|' or '='))
        {
            return string.Empty;
        }

        line = MarkdownLinkPattern.Replace(line, "$1");
        line = line
            .TrimStart('#', '-', '*', '+', ' ')
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Trim();

        return line;
    }
}