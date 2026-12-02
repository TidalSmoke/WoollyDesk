using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Themes;

namespace WoollyDesk.App.ViewModels;

public sealed class ThemeCardViewModel
{
    public ThemeCardViewModel(InstalledTheme theme, string currentThemeId, IconPreviewService icons)
    {
        Id = theme.ThemeId;
        Name = theme.Name;
        Version = theme.Version;
        Author = theme.Author ?? "未知作者";
        IsBuiltIn = theme.IsBuiltIn;
        IsCurrent = string.Equals(theme.ThemeId, currentThemeId, StringComparison.OrdinalIgnoreCase);
        CategoryCount = theme.Manifest.Categories.Count;
        Preview = icons.LoadImage(theme.PreviewLightPath ?? theme.PreviewDarkPath);
        SeasonalText = theme.Manifest.SeasonalTags.Count > 0
            ? string.Join(" · ", theme.Manifest.SeasonalTags)
            : string.Empty;
    }

    public string Id { get; }

    public string Name { get; }

    public string Version { get; }

    public string Author { get; }

    public bool IsBuiltIn { get; }

    public bool IsCurrent { get; }

    public int CategoryCount { get; }

    public ImageSource? Preview { get; }

    public string SeasonalText { get; }

    public string BadgeText => IsBuiltIn ? "内置主题" : "导入主题";

    public string CategoryText => $"{CategoryCount} / 10 个分类";

    public string VersionText => $"v{Version} · {Author}";

    public bool CanUse => !IsCurrent;

    public bool CanRemove => !IsBuiltIn;
}

public partial class ThemeCenterViewModel : PageViewModel
{
    private readonly DesktopSession _session;
    private readonly IThemeInstaller _installer;
    private readonly IThemeRemovalService _removal;
    private readonly IconPreviewService _icons;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    private string _currentThemeText = "未安装主题";

    [ObservableProperty]
    private int _themeCount;

    [ObservableProperty]
    private bool _hasThemes;

    [ObservableProperty]
    private bool _isImporting;

    [ObservableProperty]
    private int _importProgress;

    [ObservableProperty]
    private bool _isImportProgressIndeterminate;

    public ThemeCenterViewModel(
        DesktopSession session,
        IThemeInstaller installer,
        IThemeRemovalService removal,
        IconPreviewService icons,
        IDialogService dialogs)
    {
        _session = session;
        _installer = installer;
        _removal = removal;
        _icons = icons;
        _dialogs = dialogs;
    }

    public override string Key => "themes";

    public override string Title => "主题中心";

    public override string Subtitle => "管理已安装主题、导入新主题并切换整套图标";

    public override string NavGlyph => "主";

    public ObservableCollection<ThemeCardViewModel> Cards { get; } = [];

    public override Task ActivateAsync() =>
        RunAsync("正在读取主题…", async () =>
        {
            await ReloadAsync();
            StatusText = $"已安装 {ThemeCount} 个主题";
        });

    [RelayCommand]
    private Task RefreshAsync() =>
        RunAsync("正在刷新主题…", async () =>
        {
            await ReloadAsync();
            StatusText = "主题列表已刷新";
        });

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        var path = _dialogs.PickZipFile("选择主题包 (.zip)");
        if (path is null)
        {
            return;
        }

        await RunAsync("正在校验并导入主题包…", async () =>
        {
            IsImporting = true;
            IsImportProgressIndeterminate = true;
            ImportProgress = 0;
            var progress = new Progress<ThemeImportProgress>(update =>
            {
                if (!IsImporting || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                StatusText = update.Stage;
                IsImportProgressIndeterminate = update.TotalEntries == 0;
                ImportProgress = update.TotalEntries > 0 ? update.CompletedEntries * 100 / update.TotalEntries : 0;
            });

            ThemeImportResult result;
            try
            {
                result = await Task.Run(
                    () => _installer.ImportFromZipAsync(path, cancellationToken, progress),
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                StatusText = "已取消导入";
                return;
            }
            finally
            {
                IsImporting = false;
            }

            if (!result.Success || result.Theme is null)
            {
                StatusText = "导入失败";
                _dialogs.ShowError("导入失败", result.Error ?? "主题包未通过安全校验。");
                return;
            }

            await ReloadAsync();
            StatusText = $"已导入主题「{result.Theme.Name}」";
            _dialogs.ShowInfo(
                "导入成功",
                $"主题「{result.Theme.Name}」v{result.Theme.Version} 已安装到独立资源目录。\n" +
                "如需使用，请点击「使用此主题」，再到桌面管理页应用图标。");
        });
    }

    [RelayCommand]
    private async Task UseThemeAsync(ThemeCardViewModel? card)
    {
        if (card is null || card.IsCurrent)
        {
            return;
        }

        await RunAsync("正在切换当前主题…", async () =>
        {
            await _session.SetCurrentThemeAsync(card.Id);
            await ReloadAsync();
            StatusText = $"当前主题已切换为「{card.Name}」，尚未应用到桌面";
        });
    }

    [RelayCommand]
    private async Task RemoveThemeAsync(ThemeCardViewModel? card)
    {
        if (card is null || IsBusy)
        {
            return;
        }

        if (card.IsBuiltIn)
        {
            _dialogs.ShowInfo("移除主题", "内置主题不可移除。");
            return;
        }

        var confirmed = _dialogs.Confirm(
            "移除主题",
            $"将把主题「{card.Name}」移动到应用私有归档目录（不会直接删除）。\n\n" +
            "如果仍有桌面文件夹引用该主题的图标，移除会被拒绝。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await RunAsync("正在检查图标引用并移除主题…", async () =>
        {
            var result = await _removal.RemoveAsync(card.Id);

            if (!result.Success)
            {
                var references = result.ReferencingFolders.Count > 0
                    ? "\n\n仍被以下文件夹引用：\n" + string.Join(
                        Environment.NewLine,
                        result.ReferencingFolders.Take(8))
                    : string.Empty;

                StatusText = "主题移除被拒绝";
                _dialogs.ShowError("无法移除主题", (result.Error ?? "未知错误") + references);
                return;
            }

            await ReloadAsync();
            StatusText = $"主题「{card.Name}」已归档移除";
            _dialogs.ShowInfo(
                "主题已移除",
                "主题资源已移动到归档目录，未被直接删除。\n如有需要可在数据目录的 RemovedThemes 中找回。");
        });
    }

    private async Task ReloadAsync()
    {
        await _session.RefreshThemesAsync();

        Cards.Clear();
        foreach (var theme in _session.Themes)
        {
            Cards.Add(new ThemeCardViewModel(theme, _session.CurrentThemeId, _icons));
        }

        ThemeCount = Cards.Count;
        HasThemes = Cards.Count > 0;
        CurrentThemeText = _session.CurrentTheme?.Name ?? "未安装主题";
    }
}