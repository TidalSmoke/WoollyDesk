using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;

namespace WoollyDesk.Application.Recovery;

public sealed record RecoveryItemReport(string FolderPath, string? SnapshotId, bool Restored, string? Message);

public sealed record RecoveryReport(
    int TransactionsProcessed,
    int ItemsRestored,
    int ItemsSkipped,
    int ItemsFailed,
    IReadOnlyList<RecoveryItemReport> Items,
    IReadOnlyList<string> Errors)
{
    public bool NeedsAttention => ItemsFailed > 0 || Errors.Count > 0;

    public static RecoveryReport Empty { get; } = new(0, 0, 0, 0, [], []);
}

/// <summary>
/// 启动时恢复未完成事务：把处于 Prepared / Applying / RollingBack / RecoveryRequired
/// 的事务安全回滚到原始状态。遇到外部修改绝不覆盖，只标记并报告冲突。
/// </summary>
public sealed class TransactionRecoveryService
{
    private readonly IIconTransactionRepository _transactions;
    private readonly IIconEngine _engine;
    private readonly IClock _clock;
    private readonly ILogger<TransactionRecoveryService> _logger;

    public TransactionRecoveryService(
        IIconTransactionRepository transactions,
        IIconEngine engine,
        IClock clock,
        ILogger<TransactionRecoveryService> logger)
    {
        _transactions = transactions;
        _engine = engine;
        _clock = clock;
        _logger = logger;
    }

    public async Task<RecoveryReport> RecoverAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<IconTransaction> pending;
        try
        {
            pending = await _transactions.GetRecoverableAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "读取未完成事务失败。");
            return new RecoveryReport(0, 0, 0, 0, [], ["无法读取未完成事务：" + ex.Message]);
        }

        if (pending.Count == 0)
        {
            return RecoveryReport.Empty;
        }

        _logger.LogWarning("发现 {Count} 个未完成图标事务，开始安全恢复。", pending.Count);

        var items = new List<RecoveryItemReport>();
        var errors = new List<string>();
        var restored = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var transaction in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            transaction.State = TransactionState.RollingBack;
            transaction.UpdatedUtc = _clock.UtcNow;
            try
            {
                await _transactions.UpdateAsync(transaction, cancellationToken);
            }
            catch (Exception ex)
            {
                errors.Add($"事务 {transaction.Id} 状态写入失败：{ex.Message}");
            }

            var transactionFailed = false;

            foreach (var item in transaction.Items)
            {
                if (string.IsNullOrWhiteSpace(item.SnapshotId))
                {
                    item.State = TransactionItemState.Skipped;
                    skipped++;
                    continue;
                }

                IconOperationResult result;
                try
                {
                    result = await _engine.RestoreSnapshotAsync(item.SnapshotId, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    result = new IconOperationResult(
                        IconOperationStatus.Failed,
                        item.FolderPath,
                        null,
                        item.SnapshotId,
                        ex.Message);
                }

                switch (result.Status)
                {
                    case IconOperationStatus.Succeeded:
                        item.State = TransactionItemState.RolledBack;
                        item.Error = null;
                        restored++;
                        items.Add(new RecoveryItemReport(item.FolderPath, item.SnapshotId, true, null));
                        break;

                    case IconOperationStatus.Skipped:
                        item.State = TransactionItemState.RolledBack;
                        item.Error = null;
                        skipped++;
                        items.Add(new RecoveryItemReport(item.FolderPath, item.SnapshotId, true, "已处于原始状态，无需回滚。"));
                        break;

                    default:
                        item.State = TransactionItemState.RecoveryRequired;
                        item.Error = result.Message;
                        failed++;
                        transactionFailed = true;
                        items.Add(new RecoveryItemReport(item.FolderPath, item.SnapshotId, false, result.Message));
                        break;
                }

                try
                {
                    await _transactions.UpdateItemAsync(item, cancellationToken);
                }
                catch (Exception ex)
                {
                    errors.Add($"条目状态写入失败（{item.FolderPath}）：{ex.Message}");
                }
            }

            transaction.State = transactionFailed
                ? TransactionState.RecoveryRequired
                : TransactionState.RolledBack;
            transaction.UpdatedUtc = _clock.UtcNow;

            try
            {
                await _transactions.UpdateAsync(transaction, cancellationToken);
            }
            catch (Exception ex)
            {
                errors.Add($"事务 {transaction.Id} 最终状态写入失败：{ex.Message}");
            }
        }

        _logger.LogInformation(
            "事务恢复完成：处理 {Transactions} 个事务，恢复 {Restored} 项，跳过 {Skipped} 项，失败 {Failed} 项。",
            pending.Count,
            restored,
            skipped,
            failed);

        return new RecoveryReport(pending.Count, restored, skipped, failed, items, errors);
    }
}