using System.Text.Json.Serialization;
using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Domain.Transactions;

public enum TransactionKind
{
    Apply,
    Restore,
    ResetToDefault,
    SeasonSwitch,
}

/// <summary>
/// 事务状态机：Prepared → Applying → Applied。
/// 出现异常时进入 RollingBack → RolledBack，无法安全自动处理时进入 RecoveryRequired。
/// 事务记录必须先于真实文件修改落盘。
/// </summary>
public enum TransactionState
{
    Prepared,
    Applying,
    Applied,
    RollingBack,
    RolledBack,
    RecoveryRequired,
    Failed,
}

public enum TransactionItemState
{
    Pending,
    Applied,
    Failed,
    RolledBack,
    Skipped,
    RecoveryRequired,
}

public sealed class TransactionItem
{
    public long Id { get; set; }

    public Guid TransactionId { get; set; }

    public required string FolderPath { get; set; }

    public FolderIdentity? ExpectedIdentity { get; set; }

    /// <summary>本次操作前的状态快照，用于撤销本次操作。</summary>
    public string? SnapshotId { get; set; }

    /// <summary>本次操作要恢复到的目标快照（仅 Restore 类事务使用）。</summary>
    public string? TargetSnapshotId { get; set; }

    public string? TargetIconPath { get; set; }

    public int TargetIconIndex { get; set; }

    public TransactionItemState State { get; set; }

    public string? Error { get; set; }
}

public sealed class IconTransaction
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public TransactionKind Kind { get; init; }

    public TransactionState State { get; set; } = TransactionState.Prepared;

    public DateTimeOffset CreatedUtc { get; init; }

    public DateTimeOffset UpdatedUtc { get; set; }

    public string? Note { get; set; }

    public List<TransactionItem> Items { get; init; } = [];

    [JsonIgnore]
    public bool IsTerminal => State is TransactionState.Applied
        or TransactionState.RolledBack
        or TransactionState.Failed;

    [JsonIgnore]
    public bool NeedsRecovery => State is TransactionState.Prepared
        or TransactionState.Applying
        or TransactionState.RollingBack
        or TransactionState.RecoveryRequired;
}