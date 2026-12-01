using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Support;

namespace WoollyDesk.Testing;

/// <summary>
/// 模拟“快照已保存、事务已记录、真实文件已写入，但进程随即崩溃”的状态。
/// 用于验证启动恢复逻辑。
/// </summary>
public static class CrashSimulator
{
    public static async Task<IconTransaction> SimulateCrashAfterWriteAsync(
        TestWorkspace workspace,
        string folder,
        byte[] originalDesktopIni,
        byte[] plannedDesktopIni)
    {
        var identity = WindowsFolderInspector.TryGetIdentity(folder)
            ?? throw new InvalidOperationException("无法读取测试文件夹身份。");

        var snapshot = new IconSnapshot
        {
            SnapshotId = Guid.NewGuid().ToString("N"),
            FolderPath = folder,
            Identity = identity,
            DesktopIniExisted = true,
            OriginalDesktopIniBytes = originalDesktopIni,
            OriginalDesktopIniHash = HashUtil.Sha256Hex(originalDesktopIni),
            DesktopIniAttributes = FileAttributes.Hidden | FileAttributes.System,
            FolderAttributes = File.GetAttributes(folder),
            PlannedDesktopIniHash = HashUtil.Sha256Hex(plannedDesktopIni),
            PlannedRemoveDesktopIni = false,
            CapturedAtUtc = DateTimeOffset.UtcNow,
        };

        await workspace.Snapshots.SaveAsync(snapshot);

        var transaction = new IconTransaction
        {
            Kind = TransactionKind.Apply,
            State = TransactionState.Prepared,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };

        transaction.Items.Add(new TransactionItem
        {
            TransactionId = transaction.Id,
            FolderPath = folder,
            ExpectedIdentity = identity,
            SnapshotId = snapshot.SnapshotId,
            TargetIconPath = workspace.IconPath,
            State = TransactionItemState.Pending,
        });

        await workspace.Transactions.CreateAsync(transaction);

        workspace.OverwriteDesktopIni(folder, plannedDesktopIni);
        return transaction;
    }
}