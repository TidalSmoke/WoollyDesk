using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Recovery;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Support;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class PersistenceRecoveryTests
{
    [Fact]
    public async Task SnapshotStore_PersistsOriginalBytesIndependently()
    {
        using var workspace = new TestWorkspace("persist-snapshot");
        var folder = workspace.CreateFolder("快照");
        var bytes = IniTestData.Utf16LeBom("[.ShellClassInfo]\r\nIconResource=C:\\a.ico,0\r\n");
        workspace.WriteDesktopIni(folder, bytes);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        var transaction = await workspace.Transactions.GetAsync(apply.TransactionId!.Value);
        var snapshotId = transaction!.Items[0].SnapshotId;
        var snapshot = await workspace.Snapshots.GetAsync(snapshotId!);

        Assert.NotNull(snapshot);
        Assert.Equal(bytes, snapshot!.OriginalDesktopIniBytes);
        Assert.Equal(HashUtil.Sha256Hex(bytes), snapshot.OriginalDesktopIniHash);
    }

    [Fact]
    public async Task Recovery_RestoresConfigAfterSimulatedCrash_EvenWhenDatabaseIsCorrupted()
    {
        using var workspace = new TestWorkspace("persist-crash");
        var folder = workspace.CreateFolder("崩溃恢复");
        workspace.CreateFileIn(folder, "重要文件.txt", "important-content");

        var original = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=原始配置\r\nIconResource=C:\\old.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var planned = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=原始配置\r\nIconResource=C:\\new.ico,0\r\n");

        var transaction = await SimulateCrashAfterWriteAsync(workspace, folder, original, planned);
        Assert.Equal(planned, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));

        workspace.CorruptDatabase();
        workspace.RebuildServices();

        var recovery = new TransactionRecoveryService(
            workspace.Transactions,
            workspace.Engine,
            new SystemClock(),
            NullLogger<TransactionRecoveryService>.Instance);

        var report = await recovery.RecoverAsync();

        Assert.Equal(1, report.TransactionsProcessed);
        Assert.Equal(1, report.ItemsRestored);
        Assert.Equal(0, report.ItemsFailed);
        Assert.Equal(original, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));

        var restoredTransaction = await workspace.Transactions.GetAsync(transaction.Id);
        Assert.NotNull(restoredTransaction);
        Assert.Equal(TransactionState.RolledBack, restoredTransaction!.State);

        Assert.True(File.Exists(Path.Combine(folder, "重要文件.txt")));
    }

    [Fact]
    public async Task Recovery_ReportsConflictAndDoesNotOverwriteExternalChange()
    {
        using var workspace = new TestWorkspace("persist-conflict");
        var folder = workspace.CreateFolder("外部修改");
        var original = IniTestData.Utf16LeBom("[.ShellClassInfo]\r\nIconResource=C:\\old.ico,0\r\n");
        var planned = IniTestData.Utf16LeBom("[.ShellClassInfo]\r\nIconResource=C:\\new.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var transaction = await SimulateCrashAfterWriteAsync(workspace, folder, original, planned);

        var external = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nIconResource=C:\\external.ico,0\r\n; manual-edit\r\n");
        workspace.OverwriteDesktopIni(folder, external);

        var recovery = new TransactionRecoveryService(
            workspace.Transactions,
            workspace.Engine,
            new SystemClock(),
            NullLogger<TransactionRecoveryService>.Instance);

        var report = await recovery.RecoverAsync();

        Assert.Equal(1, report.ItemsFailed);
        Assert.True(report.NeedsAttention);
        Assert.Equal(external, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));

        var transactionAfter = await workspace.Transactions.GetAsync(transaction.Id);
        Assert.NotNull(transactionAfter);
        Assert.Equal(TransactionState.RecoveryRequired, transactionAfter!.State);
    }

    [Fact]
    public async Task Undo_StillWorksAfterDatabaseCorruption()
    {
        using var workspace = new TestWorkspace("persist-db-corrupt");
        var folder = workspace.CreateFolder("仅日志恢复");
        var original = IniTestData.Utf16LeBom("[.ShellClassInfo]\r\nIconResource=C:\\old.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        workspace.CorruptDatabase();
        workspace.RebuildServices();

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded, string.Join("; ", undo.Items.Select(i => i.Message)));
        Assert.Equal(original, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
    }

    [Fact]
    public async Task Undo_WithMissingSnapshot_FailsSafely()
    {
        using var workspace = new TestWorkspace("persist-missing-snapshot");
        var folder = workspace.CreateFolder("快照缺失");
        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        foreach (var file in Directory.EnumerateFiles(workspace.Paths.SnapshotDirectory))
        {
            File.Delete(file);
        }

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.False(undo!.AllSucceeded);
        Assert.Contains(undo.Items, i => i.Status == IconOperationStatus.Failed);
        Assert.True(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
    }

    private static async Task<IconTransaction> SimulateCrashAfterWriteAsync(
        TestWorkspace workspace,
        string folder,
        byte[] original,
        byte[] planned)
    {
        var identity = WindowsFolderInspector.TryGetIdentity(folder);
        Assert.NotNull(identity);

        var snapshot = new IconSnapshot
        {
            SnapshotId = Guid.NewGuid().ToString("N"),
            FolderPath = folder,
            Identity = identity!.Value,
            DesktopIniExisted = true,
            OriginalDesktopIniBytes = original,
            OriginalDesktopIniHash = HashUtil.Sha256Hex(original),
            DesktopIniAttributes = FileAttributes.Hidden | FileAttributes.System,
            FolderAttributes = File.GetAttributes(folder),
            PlannedDesktopIniHash = HashUtil.Sha256Hex(planned),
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

        // 模拟“已经写入但事务尚未标记完成”时进程崩溃。
        workspace.OverwriteDesktopIni(folder, planned);
        return transaction;
    }
}