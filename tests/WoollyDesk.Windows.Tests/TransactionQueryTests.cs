using WoollyDesk.Domain.Transactions;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class TransactionQueryTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Query_FiltersByKind()
    {
        using var workspace = new TestWorkspace("query-kind");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "应用一");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(1), "应用二");
        await SeedAsync(workspace, TransactionKind.Restore, TransactionState.Applied, BaseTime.AddMinutes(2), "恢复一");
        await SeedAsync(workspace, TransactionKind.SeasonSwitch, TransactionState.Applied, BaseTime.AddMinutes(3), "季节一");

        var page = await workspace.Transactions.QueryAsync(new TransactionQuery(Kind: TransactionKind.Apply));

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Transactions.Count);
        Assert.All(page.Transactions, t => Assert.Equal(TransactionKind.Apply, t.Kind));
    }

    [Fact]
    public async Task Query_FiltersByState_AndCombinesWithKind()
    {
        using var workspace = new TestWorkspace("query-state");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "已完成");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Failed, BaseTime.AddMinutes(1), "失败应用");
        await SeedAsync(workspace, TransactionKind.Restore, TransactionState.Failed, BaseTime.AddMinutes(2), "失败恢复");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.RecoveryRequired, BaseTime.AddMinutes(3), "待恢复");

        var failed = await workspace.Transactions.QueryAsync(new TransactionQuery(State: TransactionState.Failed));
        Assert.Equal(2, failed.TotalCount);

        var failedApply = await workspace.Transactions.QueryAsync(
            new TransactionQuery(Kind: TransactionKind.Apply, State: TransactionState.Failed));
        var entry = Assert.Single(failedApply.Transactions);
        Assert.Equal("失败应用", Path.GetFileName(entry.Items[0].FolderPath));
        Assert.Equal(1, failedApply.TotalCount);
    }

    [Fact]
    public async Task Query_SearchMatchesFolderPath_CaseInsensitive()
    {
        using var workspace = new TestWorkspace("query-search-path");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "MyStudy");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(1), "游戏");

        var page = await workspace.Transactions.QueryAsync(new TransactionQuery(SearchText: "mystudy"));

        var entry = Assert.Single(page.Transactions);
        Assert.EndsWith("MyStudy", entry.Items[0].FolderPath);
        Assert.Equal(1, page.TotalCount);
    }

    [Fact]
    public async Task Query_SearchMatchesNote()
    {
        using var workspace = new TestWorkspace("query-search-note");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "文件夹甲", note: "春季自动切换");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(1), "文件夹乙");

        var page = await workspace.Transactions.QueryAsync(new TransactionQuery(SearchText: "自动切换"));

        var entry = Assert.Single(page.Transactions);
        Assert.Equal("春季自动切换", entry.Note);
    }

    [Fact]
    public async Task Query_SearchTreatsLikeWildcardsAsLiterals()
    {
        using var workspace = new TestWorkspace("query-search-escape");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "a_b");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(1), "axb");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(2), "100%");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(3), "100x");

        var underscore = await workspace.Transactions.QueryAsync(new TransactionQuery(SearchText: "a_b"));
        var entry = Assert.Single(underscore.Transactions);
        Assert.EndsWith("a_b", entry.Items[0].FolderPath);

        var percent = await workspace.Transactions.QueryAsync(new TransactionQuery(SearchText: "100%"));
        entry = Assert.Single(percent.Transactions);
        Assert.EndsWith("100%", entry.Items[0].FolderPath);
    }

    [Fact]
    public async Task Query_PaginatesByOffset_AndReportsFilteredTotal()
    {
        using var workspace = new TestWorkspace("query-paging");
        for (var i = 0; i < 7; i++)
        {
            await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(i), "文件夹" + i);
        }

        var first = await workspace.Transactions.QueryAsync(new TransactionQuery(Offset: 0, Limit: 3));
        var second = await workspace.Transactions.QueryAsync(new TransactionQuery(Offset: 3, Limit: 3));
        var last = await workspace.Transactions.QueryAsync(new TransactionQuery(Offset: 6, Limit: 3));

        Assert.Equal(7, first.TotalCount);
        Assert.Equal(3, first.Transactions.Count);
        Assert.Equal(3, second.Transactions.Count);
        Assert.Single(last.Transactions);

        // 新 → 旧排序，且各页不重叠。
        Assert.Equal("文件夹6", Path.GetFileName(first.Transactions[0].Items[0].FolderPath));
        Assert.Equal("文件夹3", Path.GetFileName(second.Transactions[0].Items[0].FolderPath));
        Assert.Equal("文件夹0", Path.GetFileName(last.Transactions[0].Items[0].FolderPath));

        var ids = first.Transactions.Concat(second.Transactions).Concat(last.Transactions)
            .Select(t => t.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task Query_ReturnsEmptyPage_WhenNothingMatches()
    {
        using var workspace = new TestWorkspace("query-empty");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "唯一记录");

        var page = await workspace.Transactions.QueryAsync(new TransactionQuery(SearchText: "不存在的关键词"));

        Assert.Empty(page.Transactions);
        Assert.Equal(0, page.TotalCount);
    }

    [Fact]
    public async Task Query_FallsBackToJournal_WhenDatabaseCorrupted()
    {
        using var workspace = new TestWorkspace("query-journal-fallback");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "日志甲");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Failed, BaseTime.AddMinutes(1), "日志乙");
        await SeedAsync(workspace, TransactionKind.Restore, TransactionState.Applied, BaseTime.AddMinutes(2), "日志丙");

        var query = new TransactionQuery(Kind: TransactionKind.Apply, SearchText: "日志", Offset: 0, Limit: 1);
        var before = await workspace.Transactions.QueryAsync(query);

        workspace.CorruptDatabase();
        workspace.RebuildServices();

        var after = await workspace.Transactions.QueryAsync(query);

        Assert.Equal(before.TotalCount, after.TotalCount);
        Assert.Equal(
            before.Transactions.Select(t => t.Id),
            after.Transactions.Select(t => t.Id));
        Assert.Equal(2, after.TotalCount);
        Assert.Single(after.Transactions);
        Assert.Equal(TransactionState.Failed, after.Transactions[0].State);
    }

    [Fact]
    public async Task Query_ClampsOffsetAndLimit()
    {
        using var workspace = new TestWorkspace("query-clamp");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime, "甲");
        await SeedAsync(workspace, TransactionKind.Apply, TransactionState.Applied, BaseTime.AddMinutes(1), "乙");

        var page = await workspace.Transactions.QueryAsync(new TransactionQuery(Offset: -5, Limit: 0));

        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Transactions);
        Assert.Equal("乙", Path.GetFileName(page.Transactions[0].Items[0].FolderPath));
    }

    private static async Task<IconTransaction> SeedAsync(
        TestWorkspace workspace,
        TransactionKind kind,
        TransactionState state,
        DateTimeOffset createdUtc,
        string folderName,
        string? note = null)
    {
        var folder = workspace.CreateFolder(folderName);
        var transaction = new IconTransaction
        {
            Kind = kind,
            State = state,
            CreatedUtc = createdUtc,
            UpdatedUtc = createdUtc,
            Note = note,
        };

        transaction.Items.Add(new TransactionItem
        {
            TransactionId = transaction.Id,
            FolderPath = folder,
            State = TransactionItemState.Applied,
        });

        await workspace.Transactions.CreateAsync(transaction);
        return transaction;
    }
}