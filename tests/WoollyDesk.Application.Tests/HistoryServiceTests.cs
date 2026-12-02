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

    [Fact]
    public async Task PagedHistory_FilterByKind_KeepsSnapshotDetails()
    {
        using var workspace = new TestWorkspace("history-page-kind");
        var folder = workspace.CreateFolder("分页学习");
        var original = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nIconResource=C:\\old.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);
        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);
        Assert.True(undo!.AllSucceeded);

        var history = new HistoryService(
            workspace.Transactions,
            workspace.Snapshots,
            NullLogger<HistoryService>.Instance);

        var page = await history.GetPageAsync(new TransactionQuery(Kind: TransactionKind.Apply));

        Assert.Equal(1, page.TotalCount);
        var entry = Assert.Single(page.Entries);
        Assert.Equal(TransactionKind.Apply, entry.Kind);

        var item = Assert.Single(entry.Items);
        Assert.Equal(folder, item.FolderPath);
        Assert.Equal(@"C:\old.ico", item.OriginalIconPath);
        Assert.Equal(workspace.IconPath, item.TargetIconPath);
        Assert.NotNull(item.SnapshotId);
    }

    [Fact]
    public async Task PagedHistory_SearchByFolderName_AndPaginateWithTotal()
    {
        using var workspace = new TestWorkspace("history-page-search");
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 5; i++)
        {
            var folder = workspace.CreateFolder("搜索目标" + i);
            var transaction = new IconTransaction
            {
                Kind = TransactionKind.Apply,
                State = TransactionState.Applied,
                CreatedUtc = baseTime.AddMinutes(i),
                UpdatedUtc = baseTime.AddMinutes(i),
            };
            transaction.Items.Add(new TransactionItem
            {
                TransactionId = transaction.Id,
                FolderPath = folder,
                State = TransactionItemState.Applied,
            });
            await workspace.Transactions.CreateAsync(transaction);
        }

        var other = workspace.CreateFolder("无关文件夹");
        var otherTransaction = new IconTransaction
        {
            Kind = TransactionKind.Apply,
            State = TransactionState.Applied,
            CreatedUtc = baseTime.AddMinutes(5),
            UpdatedUtc = baseTime.AddMinutes(5),
        };
        otherTransaction.Items.Add(new TransactionItem
        {
            TransactionId = otherTransaction.Id,
            FolderPath = other,
            State = TransactionItemState.Applied,
        });
        await workspace.Transactions.CreateAsync(otherTransaction);

        var history = new HistoryService(
            workspace.Transactions,
            workspace.Snapshots,
            NullLogger<HistoryService>.Instance);

        var first = await history.GetPageAsync(new TransactionQuery(SearchText: "搜索目标", Offset: 0, Limit: 2));
        var last = await history.GetPageAsync(new TransactionQuery(SearchText: "搜索目标", Offset: 4, Limit: 2));

        Assert.Equal(5, first.TotalCount);
        Assert.Equal(2, first.Entries.Count);
        Assert.Single(last.Entries);
        Assert.All(first.Entries.Concat(last.Entries), e =>
            Assert.Contains("搜索目标", e.Items[0].FolderPath));
        Assert.Equal("搜索目标4", Path.GetFileName(first.Entries[0].Items[0].FolderPath));
        Assert.Equal("搜索目标0", Path.GetFileName(last.Entries[0].Items[0].FolderPath));
    }
}