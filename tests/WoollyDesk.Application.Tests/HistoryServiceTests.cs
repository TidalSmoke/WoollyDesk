using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.History;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class HistoryServiceTests
{
    [Fact]
    public async Task RecentHistory_ContainsBeforeAndAfterConfiguration()
    {
        using var workspace = new TestWorkspace("history");
        var folder = workspace.CreateFolder("历史记录");
        var original = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=原始\r\nIconResource=C:\\old.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        var history = new HistoryService(
            workspace.Transactions,
            workspace.Snapshots,
            NullLogger<HistoryService>.Instance);

        var entries = await history.GetRecentAsync(20);

        var entry = Assert.Single(entries);
        Assert.Equal(TransactionKind.Apply, entry.Kind);
        Assert.Equal(TransactionState.Applied, entry.State);
        Assert.Equal(1, entry.SucceededCount);
        Assert.Equal(0, entry.FailedCount);

        var item = Assert.Single(entry.Items);
        Assert.Equal(folder, item.FolderPath);
        Assert.Equal(@"C:\old.ico", item.OriginalIconPath);
        Assert.Equal(workspace.IconPath, item.TargetIconPath);
        Assert.NotNull(item.SnapshotId);
    }

    [Fact]
    public async Task UndoAppearsAsNewHistoryEntry()
    {
        using var workspace = new TestWorkspace("history-undo");
        var folder = workspace.CreateFolder("撤销历史");
        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);
        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded);

        var history = new HistoryService(
            workspace.Transactions,
            workspace.Snapshots,
            NullLogger<HistoryService>.Instance);

        var entries = await history.GetRecentAsync(20);

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Kind == TransactionKind.Apply);
        Assert.Contains(entries, e => e.Kind == TransactionKind.Restore && e.State == TransactionState.Applied);
    }
}