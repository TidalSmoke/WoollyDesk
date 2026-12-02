using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoollyDesk.App.Services;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.History;
using WoollyDesk.Application.Icons;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;

namespace WoollyDesk.App.ViewModels;

public partial class HistoryViewModel : PageViewModel
{
    private const int PageSize = 30;

    private readonly HistoryService _history;
    private readonly IconApplicationService _icons;
    private readonly DesktopSession _session;
    private readonly IDialogService _dialogs;
    private readonly DispatcherTimer _searchDebounce;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoTransactionCommand))]
    private HistoryEntryItemViewModel? _selectedEntry;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreOriginalCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetDefaultCommand))]
    private HistoryItemRow? _selectedItem;

    [ObservableProperty]
    private bool _hasEntries;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private HistoryKindFilter _kindFilter = HistoryFilters.Kinds[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private HistoryStateFilter _stateFilter = HistoryFilters.States[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilter))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isSearchEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageSummaryText))]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _pageIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageSummaryText))]
    [NotifyPropertyChangedFor(nameof(TotalPages))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalCount;

    public HistoryViewModel(
        HistoryService history,
        IconApplicationService icons,
        DesktopSession session,
        IDialogService dialogs)
    {
        _history = history;
        _icons = icons;
        _session = session;
        _dialogs = dialogs;

        _searchDebounce = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _searchDebounce.Tick += OnSearchDebounceTick;
    }

    public override string Key => "history";

    public override string Title => "历史记录";

    public override string Subtitle => "查看修改前后配置，并执行撤销或恢复";

    public override string NavGlyph => "史";

    public ObservableCollection<HistoryEntryItemViewModel> Entries { get; } = [];

    public IReadOnlyList<HistoryKindFilter> KindFilters => HistoryFilters.Kinds;

    public IReadOnlyList<HistoryStateFilter> StateFilters => HistoryFilters.States;

    public int TotalPages => (TotalCount + PageSize - 1) / PageSize;

    public string PageSummaryText => TotalCount == 0
        ? "共 0 条记录"
        : $"第 {PageIndex + 1} / {TotalPages} 页 · 共 {TotalCount} 条";

    public bool HasActiveFilter =>
        KindFilter.Kind is not null || StateFilter.State is not null || !string.IsNullOrWhiteSpace(SearchText);

    public string EmptyText => HasActiveFilter
        ? "没有匹配的历史记录，请调整筛选条件。"
        : "暂无历史记录。";

    public override async Task ActivateAsync()
    {
        if (!_session.HasScanned)
        {
            await _session.ScanAsync();
        }

        await RefreshCoreAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() =>
        RunAsync("正在读取历史记录…", async () =>
        {
            await RefreshCoreAsync();
            StatusText = $"共 {TotalCount} 条操作记录";
        });

    [RelayCommand(CanExecute = nameof(CanMovePrevious))]
    private Task PreviousPageAsync() =>
        RunAsync("正在读取历史记录…", async () =>
        {
            PageIndex--;
            await RefreshCoreAsync();
        });

    private bool CanMovePrevious() => PageIndex > 0;

    [RelayCommand(CanExecute = nameof(CanMoveNext))]
    private Task NextPageAsync() =>
        RunAsync("正在读取历史记录…", async () =>
        {
            PageIndex++;
            await RefreshCoreAsync();
        });

    private bool CanMoveNext() => (PageIndex + 1) * PageSize < TotalCount;

    partial void OnKindFilterChanged(HistoryKindFilter value) => _ = ReloadFromFirstPageAsync();

    partial void OnStateFilterChanged(HistoryStateFilter value) => _ = ReloadFromFirstPageAsync();

    partial void OnSearchTextChanged(string value)
    {
        IsSearchEmpty = string.IsNullOrWhiteSpace(value);
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private async void OnSearchDebounceTick(object? sender, EventArgs e)
    {
        _searchDebounce.Stop();
        await ReloadFromFirstPageAsync();
    }

    private Task ReloadFromFirstPageAsync() =>
        RunAsync("正在读取历史记录…", async () =>
        {
            PageIndex = 0;
            await RefreshCoreAsync();
        });

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoTransactionAsync()
    {
        var entry = SelectedEntry;
        if (entry is null)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "撤销整笔事务",
            $"将按该事务记录的原始状态，恢复 {entry.Items.Count} 个文件夹的图标配置。\n\n" +
            "如果某个文件夹的配置已被外部修改，恢复会被安全拒绝，不会覆盖。\n\n" +
            "此操作不会移动或删除任何用户文件。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await ExecuteAsync("正在撤销事务…", "撤销结果", async () =>
        {
            var result = await _icons.UndoTransactionAsync(entry.Entry.Id);
            if (result is null)
            {
                _dialogs.ShowError("撤销失败", "找不到对应的事务记录。");
                return;
            }

            await RefreshAfterChangeAsync();
            ReportBatch(result, "撤销结果");
        });
    }

    private bool CanUndo() => SelectedEntry is not null;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreOriginalAsync()
    {
        var row = SelectedItem;
        if (row?.Item.SnapshotId is null)
        {
            _dialogs.ShowInfo("恢复原始配置", "该条目不包含可用的原始状态快照。");
            return;
        }

        var confirmed = _dialogs.Confirm(
            "恢复原始配置",
            $"将把文件夹恢复到该次操作之前的状态：\n{row.FullPath}\n\n" +
            "外部已修改的配置不会被覆盖。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await ExecuteAsync("正在恢复原始配置…", "恢复结果", async () =>
        {
            var result = await _icons.RestoreOriginalAsync(row.Item.SnapshotId!);
            await RefreshAfterChangeAsync();
            ReportOperation(result, "恢复原始配置");
        });
    }

    private bool CanRestore() => SelectedItem?.Item.SnapshotId is not null;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetDefaultAsync()
    {
        var row = SelectedItem;
        if (row is null)
        {
            return;
        }

        var confirmed = _dialogs.Confirm(
            "恢复 Windows 默认图标",
            $"将移除该文件夹的图标配置，并保留 desktop.ini 中的其他设置：\n{row.FullPath}\n\n" +
            "此操作可以再次撤销。是否继续？");

        if (!confirmed)
        {
            return;
        }

        await ExecuteAsync("正在恢复默认图标…", "恢复结果", async () =>
        {
            var result = await _icons.ResetToWindowsDefaultAsync(row.Item.FolderPath, row.Item.Identity);
            await RefreshAfterChangeAsync();
            ReportOperation(result, "恢复默认图标");
        });
    }

    private bool CanReset() => SelectedItem is not null;

    partial void OnSelectedEntryChanged(HistoryEntryItemViewModel? value)
    {
        SelectedItem = value?.Items.FirstOrDefault();
    }

    private async Task ExecuteAsync(string busyText, string title, Func<Task> action)
    {
        IsBusy = true;
        StatusText = busyText;

        try
        {
            await action();
        }
        catch (Exception ex)
        {
            StatusText = "操作失败：" + ex.Message;
            _dialogs.ShowError(title, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAfterChangeAsync()
    {
        await _session.ScanAsync();
        await RefreshCoreAsync(selectNewest: true);
    }

    private async Task RefreshCoreAsync(bool selectNewest = false)
    {
        if (selectNewest)
        {
            PageIndex = 0;
        }

        var selectedId = selectNewest ? (Guid?)null : SelectedEntry?.Entry.Id;
        var page = await _history.GetPageAsync(BuildQuery());

        // 记录数减少（例如撤销后）导致当前页超出范围时，回退到最后一页。
        if (page.Entries.Count == 0 && page.TotalCount > 0 && PageIndex > 0)
        {
            PageIndex = (page.TotalCount - 1) / PageSize;
            page = await _history.GetPageAsync(BuildQuery());
        }

        Entries.Clear();
        foreach (var entry in page.Entries)
        {
            Entries.Add(new HistoryEntryItemViewModel(entry));
        }

        TotalCount = page.TotalCount;
        HasEntries = Entries.Count > 0;
        SelectedEntry = Entries.FirstOrDefault(entry => entry.Entry.Id == selectedId)
                        ?? Entries.FirstOrDefault();
    }

    private TransactionQuery BuildQuery() => new(
        KindFilter.Kind,
        StateFilter.State,
        string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
        PageIndex * PageSize,
        PageSize);

    private void ReportBatch(BatchIconResult result, string title)
    {
        var succeeded = result.Items.Count(static i => i.Status == IconOperationStatus.Succeeded);
        var skipped = result.Items.Count(static i => i.Status == IconOperationStatus.Skipped);
        var problems = result.Items
            .Where(static i => i.Status is not IconOperationStatus.Succeeded and not IconOperationStatus.Skipped)
            .ToList();

        var summary = $"成功 {succeeded} 个 · 跳过 {skipped} 个 · 失败 {problems.Count} 个";

        if (problems.Count > 0)
        {
            var details = string.Join(
                Environment.NewLine,
                problems.Take(8).Select(static item =>
                    $"{SafeName(item.FolderPath)}：{item.Message ?? "未知原因"}"));
            _dialogs.ShowError(title, summary + Environment.NewLine + Environment.NewLine + details);
        }
        else
        {
            _dialogs.ShowInfo(title, summary);
        }

        StatusText = summary;
    }

    private void ReportOperation(IconOperationResult result, string title)
    {
        if (result.Succeeded)
        {
            StatusText = title + "完成";
            _dialogs.ShowInfo(title, "操作已完成，桌面可能需要按 F5 刷新。");
            return;
        }

        StatusText = title + "未完成";
        _dialogs.ShowError(title, result.Message ?? $"状态：{result.Status}");
    }

    private static string SafeName(string path)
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