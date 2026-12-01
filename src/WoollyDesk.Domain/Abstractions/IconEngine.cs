using WoollyDesk.Domain.Icons;

namespace WoollyDesk.Domain.Abstractions;

/// <summary>
/// 唯一允许修改真实文件夹图标的入口。
/// 界面与 AI 模块不得绕过此接口直接写文件。
/// </summary>
public interface IIconEngine
{
    Task<IconOperationResult> ApplyAsync(IconApplyRequest request, CancellationToken cancellationToken = default);

    Task<BatchIconResult> ApplyManyAsync(
        IReadOnlyList<IconApplyRequest> requests,
        BatchIconOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>撤销单次操作：按快照恢复该文件夹的原始状态。</summary>
    Task<IconOperationResult> RestoreSnapshotAsync(string snapshotId, CancellationToken cancellationToken = default);

    /// <summary>撤销一整笔事务涉及的所有文件夹。事务不存在时返回 null。</summary>
    Task<BatchIconResult?> RestoreTransactionAsync(Guid transactionId, CancellationToken cancellationToken = default);

    /// <summary>移除自定义图标配置，回到 Windows 默认图标（保留 desktop.ini 其他配置）。</summary>
    Task<IconOperationResult> ResetToDefaultAsync(IconResetRequest request, CancellationToken cancellationToken = default);
}

public interface IIconSnapshotStore
{
    Task SaveAsync(IconSnapshot snapshot, CancellationToken cancellationToken = default);

    Task<IconSnapshot?> GetAsync(string snapshotId, CancellationToken cancellationToken = default);
}

public interface IShellNotifier
{
    /// <summary>通知资源管理器刷新指定文件夹图标。不得执行全局破坏性图标缓存清理。</summary>
    void NotifyFolderChanged(string folderPath);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}