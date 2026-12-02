using System.IO;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using WoollyDesk.Application.History;
using WoollyDesk.Domain.Transactions;

namespace WoollyDesk.App.ViewModels;

public static class DisplayText
{
    public static string Kind(TransactionKind kind) => kind switch
    {
        TransactionKind.Apply => "应用图标",
        TransactionKind.Restore => "恢复配置",
        TransactionKind.ResetToDefault => "恢复默认图标",
        TransactionKind.SeasonSwitch => "季节切换",
        _ => kind.ToString(),
    };

    public static string State(TransactionState state) => state switch
    {
        TransactionState.Prepared => "准备中",
        TransactionState.Applying => "执行中",
        TransactionState.Applied => "已完成",
        TransactionState.RollingBack => "回滚中",
        TransactionState.RolledBack => "已回滚",
        TransactionState.RecoveryRequired => "需要恢复",
        TransactionState.Failed => "失败",
        _ => state.ToString(),
    };

    public static string ItemState(TransactionItemState state) => state switch
    {
        TransactionItemState.Pending => "等待中",
        TransactionItemState.Applied => "已应用",
        TransactionItemState.Failed => "失败",
        TransactionItemState.RolledBack => "已回滚",
        TransactionItemState.Skipped => "已跳过",
        TransactionItemState.RecoveryRequired => "需要恢复",
        _ => state.ToString(),
    };

    public static string Time(DateTimeOffset utc) => utc.ToLocalTime().ToString("MM-dd HH:mm");

    public static string FullTime(DateTimeOffset utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
}

public static class DisplayPalette
{
    private static readonly Brush Success = Frozen("#4E6B58");
    private static readonly Brush Warning = Frozen("#8A6D3B");
    private static readonly Brush Danger = Frozen("#A25757");
    private static readonly Brush Neutral = Frozen("#6F7672");

    public static Brush ForState(TransactionState state) => state switch
    {
        TransactionState.Applied => Success,
        TransactionState.RolledBack => Neutral,
        TransactionState.Failed => Danger,
        TransactionState.RecoveryRequired => Danger,
        _ => Warning,
    };

    public static Brush ForItemState(TransactionItemState state) => state switch
    {
        TransactionItemState.Applied => Success,
        TransactionItemState.RolledBack => Neutral,
        TransactionItemState.Failed => Danger,
        TransactionItemState.RecoveryRequired => Danger,
        TransactionItemState.Skipped => Warning,
        _ => Warning,
    };

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed record HistoryKindFilter(string Label, TransactionKind? Kind)
{
    public override string ToString() => Label;
}

public sealed record HistoryStateFilter(string Label, TransactionState? State)
{
    public override string ToString() => Label;
}

/// <summary>历史页筛选下拉选项：首项为「全部」，其余复用统一显示文本。</summary>
public static class HistoryFilters
{
    public static IReadOnlyList<HistoryKindFilter> Kinds { get; } =
    [
        new("全部类型", null),
        new(DisplayText.Kind(TransactionKind.Apply), TransactionKind.Apply),
        new(DisplayText.Kind(TransactionKind.Restore), TransactionKind.Restore),
        new(DisplayText.Kind(TransactionKind.ResetToDefault), TransactionKind.ResetToDefault),
        new(DisplayText.Kind(TransactionKind.SeasonSwitch), TransactionKind.SeasonSwitch),
    ];

    public static IReadOnlyList<HistoryStateFilter> States { get; } =
    [
        new("全部状态", null),
        new(DisplayText.State(TransactionState.Applied), TransactionState.Applied),
        new(DisplayText.State(TransactionState.RolledBack), TransactionState.RolledBack),
        new(DisplayText.State(TransactionState.RecoveryRequired), TransactionState.RecoveryRequired),
        new(DisplayText.State(TransactionState.Failed), TransactionState.Failed),
        new(DisplayText.State(TransactionState.Prepared), TransactionState.Prepared),
        new(DisplayText.State(TransactionState.Applying), TransactionState.Applying),
        new(DisplayText.State(TransactionState.RollingBack), TransactionState.RollingBack),
    ];
}

public sealed class HistoryItemRow
{
    public HistoryItemRow(HistoryItemView item)
    {
        Item = item;
        FolderName = SafeName(item.FolderPath);
        FullPath = item.FolderPath;
        StateText = DisplayText.ItemState(item.State);
        StateBrush = DisplayPalette.ForItemState(item.State);
        HasError = !string.IsNullOrWhiteSpace(item.Error);
        ErrorText = item.Error ?? string.Empty;
        OriginalText = FormatIcon(item.OriginalIconPath, item.OriginalIconIndex);
        TargetText = item.TargetIconPath is not null
            ? FormatIcon(item.TargetIconPath, item.TargetIconIndex)
            : FormatIcon(item.TargetOriginalIconPath, item.TargetOriginalIconIndex);
        HasSnapshot = !string.IsNullOrWhiteSpace(item.SnapshotId);
    }

    public HistoryItemView Item { get; }

    public string FolderName { get; }

    public string FullPath { get; }

    public string StateText { get; }

    public Brush StateBrush { get; }

    public string OriginalText { get; }

    public string TargetText { get; }

    public string ErrorText { get; }

    public bool HasError { get; }

    public bool HasSnapshot { get; }

    private static string FormatIcon(string? path, int? index) =>
        path is null ? "Windows 默认图标" : $"{path},{index ?? 0}";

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

public sealed class HistoryEntryItemViewModel
{
    public HistoryEntryItemViewModel(HistoryEntryView entry)
    {
        Entry = entry;
        Items = entry.Items.Select(static item => new HistoryItemRow(item)).ToList();
    }

    public HistoryEntryView Entry { get; }

    public IReadOnlyList<HistoryItemRow> Items { get; }

    public string TimeText => DisplayText.Time(Entry.CreatedUtc);

    public string FullTimeText => DisplayText.FullTime(Entry.CreatedUtc);

    public string KindText => DisplayText.Kind(Entry.Kind);

    public string StateText => DisplayText.State(Entry.State);

    public Brush StateBrush => DisplayPalette.ForState(Entry.State);

    public string SummaryText => $"{Entry.Items.Count} 个文件夹 · 成功 {Entry.SucceededCount}"
        + (Entry.FailedCount > 0 ? $" · 失败 {Entry.FailedCount}" : string.Empty);

    public string NoteText => string.IsNullOrWhiteSpace(Entry.Note) ? string.Empty : Entry.Note!;

    public bool HasNote => !string.IsNullOrWhiteSpace(Entry.Note);

    public bool NeedsAttention => Entry.NeedsAttention;
}