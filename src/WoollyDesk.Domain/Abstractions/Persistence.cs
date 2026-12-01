using WoollyDesk.Domain.Transactions;

namespace WoollyDesk.Domain.Abstractions;

public interface IIconTransactionRepository
{
    Task CreateAsync(IconTransaction transaction, CancellationToken cancellationToken = default);

    Task UpdateAsync(IconTransaction transaction, CancellationToken cancellationToken = default);

    Task UpdateItemAsync(TransactionItem item, CancellationToken cancellationToken = default);

    Task<IconTransaction?> GetAsync(Guid transactionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 返回所有未完成事务（Prepared / Applying / RollingBack / RecoveryRequired）。
    /// 实现必须同时参考独立事务日志，主数据库损坏时仍可恢复。
    /// </summary>
    Task<IReadOnlyList<IconTransaction>> GetRecoverableAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IconTransaction>> GetRecentAsync(int limit, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IconTransaction>> GetByFolderAsync(string folderPath, int limit, CancellationToken cancellationToken = default);
}