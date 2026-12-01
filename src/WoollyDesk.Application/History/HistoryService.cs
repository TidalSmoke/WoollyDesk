using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;

namespace WoollyDesk.Application.History;

public sealed record HistoryItemView(
    string FolderPath,
    FolderIdentity? Identity,
    TransactionItemState State,
    string? Error,
    string? SnapshotId,
    string? TargetSnapshotId,
    string? TargetIconPath,
    int TargetIconIndex,
    string? OriginalIconPath,
    int? OriginalIconIndex,
    string? TargetOriginalIconPath,
    int? TargetOriginalIconIndex);

public sealed record HistoryEntryView(
    Guid Id,
    TransactionKind Kind,
    TransactionState State,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string? Note,
    IReadOnlyList<HistoryItemView> Items)
{
    public int SucceededCount => Items.Count(static i => i.State == TransactionItemState.Applied);

    public int FailedCount => Items.Count(static i =>
        i.State is TransactionItemState.Failed or TransactionItemState.RecoveryRequired);

    public bool NeedsAttention => State == TransactionState.RecoveryRequired;
}

/// <summary>
/// 历史记录读取：事务 + 原始状态快照，供界面展示修改前后配置与恢复操作。
/// </summary>
public sealed class HistoryService
{
    private readonly IIconTransactionRepository _transactions;
    private readonly IIconSnapshotStore _snapshots;
    private readonly ILogger<HistoryService> _logger;

    public HistoryService(
        IIconTransactionRepository transactions,
        IIconSnapshotStore snapshots,
        ILogger<HistoryService> logger)
    {
        _transactions = transactions;
        _snapshots = snapshots;
        _logger = logger;
    }

    public async Task<IReadOnlyList<HistoryEntryView>> GetRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var transactions = await _transactions.GetRecentAsync(limit, cancellationToken);
        var entries = new List<HistoryEntryView>(transactions.Count);

        foreach (var transaction in transactions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var items = new List<HistoryItemView>(transaction.Items.Count);

            foreach (var item in transaction.Items.OrderBy(static i => i.FolderPath, StringComparer.CurrentCultureIgnoreCase))
            {
                IconSnapshot? snapshot = null;
                if (!string.IsNullOrWhiteSpace(item.SnapshotId))
                {
                    try
                    {
                        snapshot = await _snapshots.GetAsync(item.SnapshotId, cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "历史记录快照读取失败：{SnapshotId}", item.SnapshotId);
                    }
                }

                IconSnapshot? targetSnapshot = null;
                if (!string.IsNullOrWhiteSpace(item.TargetSnapshotId))
                {
                    try
                    {
                        targetSnapshot = await _snapshots.GetAsync(item.TargetSnapshotId, cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "历史记录目标快照读取失败：{SnapshotId}", item.TargetSnapshotId);
                    }
                }

                items.Add(new HistoryItemView(
                    item.FolderPath,
                    item.ExpectedIdentity ?? snapshot?.Identity,
                    item.State,
                    item.Error,
                    item.SnapshotId,
                    item.TargetSnapshotId,
                    item.TargetIconPath,
                    item.TargetIconIndex,
                    snapshot?.OriginalIconPath,
                    snapshot?.OriginalIconIndex,
                    targetSnapshot?.OriginalIconPath,
                    targetSnapshot?.OriginalIconIndex));
            }

            entries.Add(new HistoryEntryView(
                transaction.Id,
                transaction.Kind,
                transaction.State,
                transaction.CreatedUtc,
                transaction.UpdatedUtc,
                transaction.Note,
                items));
        }

        return entries;
    }
}