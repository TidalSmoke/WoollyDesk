using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Domain.Icons;

namespace WoollyDesk.App.ViewModels;

public partial class DesktopViewModel : PageViewModel
{
    private readonly DesktopSession _session;
    private readonly IconPreviewService _icons;
    private readonly IDialogService _dialogs;

    private List<FolderItemViewModel> _all = [];
    private bool _suppressThemeChange;
    private bool _rebuilding;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ThemeOption? _selectedTheme;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private string _summaryText = "尚未扫描";

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private bool _isSearchEmpty = true;

    public DesktopViewModel(
        DesktopSession session,
        IconPreviewService icons,
        IDialogService dialogs)
    {
        _session = session;
        _icons = icons;
        _dialogs = dialogs;
    }

    public override string Key => "desktop";

    public override string Title => "桌面管理";

    public override string Subtitle => "为文件夹手动匹配分类，并按当前主题应用图标";

    public override string NavGlyph => "桌";

    public ObservableCollection<FolderItemViewModel> Items { get; } = [];

    public ObservableCollection<ThemeOption> Themes { get; } = [];

    public IReadOnlyList<CategoryOption> Categories => CategoryOption.All;

    public override async Task ActivateAsync()
    {
        OnPropertyChanged(nameof(Categories));
        LoadThemes();

        if (!_session.HasScanned)
        {
            await RunAsync("正在只读扫描桌面…", async () => await _session.ScanAsync());
        }

        Rebuild();
    }

    [RelayCommand]
    private Task ScanAsync()
    {
        var selected = SelectedIds();
        return RunAsync("正在只读扫描桌面…", async () =>
        {
            await _session.ScanAsync();
            LoadThemes();
            Rebuild(selected);
            StatusText = $"扫描完成 · {_session.Folders.Count} 个文件夹";
        });
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in Items.Where(static i => i.CanApply))
        {
            item.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var item in _all)
        {
            item.IsSelected = false;
        }
    }

    [RelayCommand]
    private async Task ApplySelectedAsync()
    {
        var chosen = _all.Where(static i => i.IsSelected).ToList();
        if (chosen.Count == 0)
        {
            _dialogs.ShowInfo("应用图标", "请先勾选需要处理的文件夹。");
            return;
        }

        var ready = chosen.Where(static i => i.CanApply && i.SelectedCategory?.Id is not null).ToList();
        var unclassified = chosen.Count(static i => i.CanApply && i.SelectedCategory?.Id is null);

        if (ready.Count == 0)
        {
            _dialogs.ShowInfo(
                "应用图标",
                unclassified > 0
                    ? "所选文件夹尚未选择分类，已取消。"
                    : "所选文件夹不可应用（可能为联接或无权限）。");
            return;
        }

        var note = unclassified > 0 ? $"\n另有 {unclassified} 个未选择分类，将保持原样。" : string.Empty;
        var confirmed = _dialogs.Confirm(
            "应用主题图标",
            $"将向 {ready.Count} 个文件夹写入图标配置（desktop.ini）。{note}\n\n" +
            $"主题：{_session.CurrentTheme?.Name ?? _session.CurrentThemeId}\n\n" +
            "不会移动、删除或修改任何用户文件。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await ApplyCoreAsync(ready.Select(static i => i.FolderId).ToList());
    }

    [RelayCommand]
    private async Task ApplyAllMatchedAsync()
    {
        var ready = _all.Where(static i => i.CanApply && i.SelectedCategory?.Id is not null).ToList();
        if (ready.Count == 0)
        {
            _dialogs.ShowInfo("应用全部已匹配", "目前没有已匹配分类、可应用的文件夹。");
            return;
        }

        var confirmed = _dialogs.Confirm(
            "应用全部已匹配",
            $"将向 {ready.Count} 个已匹配文件夹写入图标配置（desktop.ini）。\n\n" +
            $"主题：{_session.CurrentTheme?.Name ?? _session.CurrentThemeId}\n\n" +
            "不会移动、删除或修改任何用户文件。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await ApplyCoreAsync(ready.Select(static i => i.FolderId).ToList());
    }

    private async Task ApplyCoreAsync(IReadOnlyList<string> folderIds)
    {
        var selected = SelectedIds();
        IsBusy = true;
        StatusText = "正在应用图标…";

        try
        {
            var result = await Task.Run(() => _session.ApplyAsync(folderIds, rollbackOnFailure: true));
            await _session.ScanAsync();
            Rebuild(selected);
            ReportResult(result);
        }
        catch (Exception ex)
        {
            StatusText = "应用失败：" + ex.Message;
            _dialogs.ShowError("应用失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ReportResult(BatchIconResult result)
    {
        if (result.Items.Count == 0)
        {
            StatusText = "没有可应用的目标。";
            return;
        }

        var succeeded = result.Items.Count(static i => i.Status == IconOperationStatus.Succeeded);
        var rolledBack = result.Items.Count(static i => i.Status == IconOperationStatus.RolledBack);
        var skipped = result.Items.Count(static i => i.Status == IconOperationStatus.Skipped);
        var failed = result.Items
            .Where(static i => i.Status is not IconOperationStatus.Succeeded and not IconOperationStatus.Skipped)
            .ToList();

        var summary = $"成功 {succeeded} 个";
        if (rolledBack > 0)
        {
            summary += $" · 已回滚 {rolledBack} 个";
        }

        if (skipped > 0)
        {
            summary += $" · 跳过 {skipped} 个";
        }

        if (failed.Count > 0)
        {
            summary += $" · 失败 {failed.Count} 个";
            var details = string.Join(
                Environment.NewLine,
                failed.Take(8).Select(static item =>
                    $"{SafeFolderName(item.FolderPath)}：{item.Message ?? "未知原因"}"));
            _dialogs.ShowError("应用结果", summary + Environment.NewLine + Environment.NewLine + details);
        }
        else
        {
            _dialogs.ShowInfo("应用结果", summary + Environment.NewLine + "图标配置已写入，桌面可能需要按 F5 刷新。");
        }

        StatusText = summary;
    }

    private void LoadThemes()
    {
        _suppressThemeChange = true;

        Themes.Clear();
        foreach (var theme in _session.Themes)
        {
            Themes.Add(new ThemeOption(theme.ThemeId, theme.Name, theme.Version));
        }

        SelectedTheme = Themes.FirstOrDefault(theme =>
                           string.Equals(theme.Id, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase))
                       ?? Themes.FirstOrDefault();

        _suppressThemeChange = false;
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (_suppressThemeChange || value is null)
        {
            return;
        }

        if (string.Equals(value.Id, _session.CurrentThemeId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = ChangeThemeAsync(value);
    }

    private async Task ChangeThemeAsync(ThemeOption option)
    {
        var selected = SelectedIds();

        try
        {
            await _session.SetCurrentThemeAsync(option.Id);
            Rebuild(selected);
            StatusText = $"当前主题已切换为「{option.Name}」。尚未应用到桌面。";
        }
        catch (Exception ex)
        {
            StatusText = "切换主题失败：" + ex.Message;
        }
    }

    private void Rebuild(HashSet<string>? preserveSelection = null)
    {
        preserveSelection ??= SelectedIds();

        _rebuilding = true;

        foreach (var item in _all)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
        }

        _all = _session.Folders
            .Select(state => new FolderItemViewModel(
                state,
                _icons,
                _session.ThemeIconPaths,
                SaveCategoryAsync))
            .ToList();

        foreach (var item in _all)
        {
            item.PropertyChanged += OnItemPropertyChanged;
            if (preserveSelection.Contains(item.FolderId))
            {
                item.IsSelected = true;
            }
        }

        ApplyFilter();
        UpdateSummary();

        _rebuilding = false;
    }

    private async Task SaveCategoryAsync(FolderItemViewModel item)
    {
        if (_rebuilding || item.SelectedCategory is null)
        {
            UpdateSummary();
            return;
        }

        try
        {
            if (item.SelectedCategory.Id is { } category)
            {
                await _session.SetCategoryAsync(item.FolderId, category);
                StatusText = $"已保存「{item.Name}」的分类：{item.SelectedCategory.DisplayName}";
            }
            else
            {
                await _session.ClearCategoryAsync(item.FolderId);
                StatusText = $"已将「{item.Name}」设为待匹配";
            }
        }
        catch (Exception ex)
        {
            Rebuild();
            StatusText = "保存分类失败：" + ex.Message;
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var snapshot = _session.Snapshot;
        if (snapshot is null)
        {
            SummaryText = "尚未扫描";
            return;
        }

        SummaryText =
            $"{snapshot.Folders.Count} 个文件夹 · 已应用 {snapshot.AppliedCount} · 已匹配 {snapshot.MatchedCount} · 待匹配 {snapshot.PendingCount} · 已跳过 {snapshot.SkippedCount}";
    }

    private void ApplyFilter()
    {
        Items.Clear();

        var keyword = SearchText.Trim();
        foreach (var item in _all)
        {
            if (keyword.Length == 0 ||
                item.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) ||
                item.FullPath.Contains(keyword, StringComparison.CurrentCultureIgnoreCase))
            {
                Items.Add(item);
            }
        }

        HasItems = Items.Count > 0;
        SelectedCount = _all.Count(static i => i.IsSelected);
    }

    private HashSet<string> SelectedIds() =>
        _all.Where(static i => i.IsSelected)
            .Select(static i => i.FolderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FolderItemViewModel.IsSelected))
        {
            SelectedCount = _all.Count(static i => i.IsSelected);
        }
    }

    partial void OnSearchTextChanged(string value)
{
    IsSearchEmpty = string.IsNullOrWhiteSpace(value);
    ApplyFilter();
}

    private static string SafeFolderName(string path)
    {
        try
        {
            return Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        }
        catch (Exception)
        {
            return path;
        }
    }
}