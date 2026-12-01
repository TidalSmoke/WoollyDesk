using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Support;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class WindowsIconEngineTests
{
    [Fact]
    public async Task Apply_CreatesDesktopIni_AndMarksFolder()
    {
        using var workspace = new TestWorkspace("engine-apply");
        var folder = workspace.CreateFolder("学习资料");
        workspace.CreateFileIn(folder, "笔记.txt", "hello");

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));

        Assert.True(result.Succeeded, result.Message);
        Assert.NotNull(result.TransactionId);

        var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
        Assert.True(File.Exists(iniPath));

        var attributes = File.GetAttributes(iniPath);
        Assert.True(attributes.HasFlag(FileAttributes.Hidden));
        Assert.True(attributes.HasFlag(FileAttributes.System));
        Assert.True(File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly));

        var state = DesktopIniReader.Read(folder);
        Assert.NotNull(state.Icon);
        Assert.Equal(workspace.IconPath, state.Icon!.IconPath);
        Assert.Equal(0, state.Icon.IconIndex);

        Assert.Single(workspace.Shell.Paths);
        Assert.Equal(folder, workspace.Shell.Paths[0], ignoreCase: true);

        var transaction = await workspace.Transactions.GetAsync(result.TransactionId!.Value);
        Assert.NotNull(transaction);
        Assert.Equal(TransactionState.Applied, transaction!.State);
        Assert.Single(transaction.Items);
        Assert.Equal(TransactionItemState.Applied, transaction.Items[0].State);
    }

    [Fact]
    public async Task Apply_PreservesExistingDesktopIniSettingsAndEncoding()
    {
        using var workspace = new TestWorkspace("engine-preserve");
        var folder = workspace.CreateFolder("项目");
        workspace.CreateFileIn(folder, "readme.md", "# project");

        var original =
            "[.ShellClassInfo]\r\n" +
            "InfoTip=项目资料\r\n" +
            "IconResource=C:\\old\\项目.ico,0\r\n" +
            "\r\n" +
            "[Other]\r\n" +
            "Key=Value\r\n";

        workspace.WriteDesktopIni(folder, IniTestData.Utf16LeBom(original));

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(result.Succeeded, result.Message);

        var bytes = File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder));
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);

        var state = DesktopIniReader.Read(folder);
        var document = IniDocument.Parse(bytes);
        Assert.Equal("项目资料", document.GetValue(".ShellClassInfo", "InfoTip"));
        Assert.Equal("Value", document.GetValue("Other", "Key"));
        Assert.Equal(workspace.IconPath + ",0", document.GetValue(".ShellClassInfo", "IconResource"));
        Assert.Equal(workspace.IconPath, state.Icon!.IconPath);
    }

    [Fact]
    public async Task Undo_RestoresOriginalDesktopIniBytesExactly()
    {
        using var workspace = new TestWorkspace("engine-undo");
        var folder = workspace.CreateFolder("文档");
        workspace.CreateFileIn(folder, "报告.docx", "user-content");

        var original =
            "; 用户配置\r\n" +
            "[.ShellClassInfo]\r\n" +
            "InfoTip=保留我\r\n" +
            "IconResource=C:\\old\\a.ico,0\r\n";
        workspace.WriteDesktopIni(folder, IniTestData.Utf16LeBom(original));
        var originalBytes = File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder));
        var originalFolderAttributes = File.GetAttributes(folder);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded, apply.Message);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded, string.Join("; ", undo.Items.Select(i => i.Message)));
        Assert.Equal(originalBytes, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
        Assert.Equal(originalFolderAttributes, File.GetAttributes(folder));
        Assert.True(File.Exists(Path.Combine(folder, "报告.docx")));
    }

    [Fact]
    public async Task Undo_RemovesDesktopIniThatDidNotExistBefore()
    {
        using var workspace = new TestWorkspace("engine-undo-new");
        var folder = workspace.CreateFolder("临时");
        workspace.CreateFileIn(folder, "草稿.txt", "draft");

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded, apply.Message);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
        Assert.False(File.GetAttributes(folder).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.Exists(Path.Combine(folder, "草稿.txt")));
    }

    [Fact]
    public async Task Undo_RefusesToOverwriteExternalModification()
    {
        using var workspace = new TestWorkspace("engine-conflict");
        var folder = workspace.CreateFolder("被外部修改");
        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
        var externalBytes = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nIconResource=C:\\external.ico,0\r\n; external-change-marker\r\n");
        workspace.OverwriteDesktopIni(folder, externalBytes);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.Contains(undo!.Items, item => item.Status is IconOperationStatus.Conflict or IconOperationStatus.Failed);
        Assert.Equal(externalBytes, File.ReadAllBytes(iniPath));
    }

    [Fact]
    public async Task Apply_RefusesReparsePoint()
    {
        using var workspace = new TestWorkspace("engine-reparse");
        var realFolder = workspace.CreateFolder("真实文件夹");
        workspace.CreateFileIn(realFolder, "a.txt", "a");
        var junction = workspace.CreateJunction("快捷方式", realFolder);

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(junction, null, workspace.IconPath));

        Assert.Equal(IconOperationStatus.UnsafeTarget, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(junction)));
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(realFolder)));
    }

    [Fact]
    public async Task Apply_RefusesFolderOutsideAllowedRoot()
    {
        using var workspace = new TestWorkspace("engine-scope");
        var outside = workspace.CreateOutsideFolder("外部目录");

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(outside, null, workspace.IconPath));

        Assert.Equal(IconOperationStatus.NotAllowed, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(outside)));
    }

    [Fact]
    public async Task Apply_RefusesIdentityMismatch()
    {
        using var workspace = new TestWorkspace("engine-identity");
        var folder = workspace.CreateFolder("身份测试");
        var wrongIdentity = new FolderIdentity(0xDEADBEEF, 0x11111111, 0x22222222);

        var result = await workspace.Engine.ApplyAsync(
            new IconApplyRequest(folder, wrongIdentity, workspace.IconPath));

        Assert.Equal(IconOperationStatus.Conflict, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
    }

    [Fact]
    public async Task Apply_RefusesReplacedFolderWithSameName()
    {
        using var workspace = new TestWorkspace("engine-replaced");
        var folder = workspace.CreateFolder("会被替换");
        var identity = WindowsFolderInspector.TryGetIdentity(folder);
        Assert.NotNull(identity);

        // 用另一个真实文件夹替换原路径，确保文件 ID 不同（避免同路径删除重建时 ID 被复用）。
        var replacement = workspace.CreateFolder("替身");
        Directory.Delete(folder);
        Directory.Move(replacement, folder);

        var result = await workspace.Engine.ApplyAsync(
            new IconApplyRequest(folder, identity, workspace.IconPath));

        Assert.Equal(IconOperationStatus.Conflict, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
    }

    [Fact]
    public async Task Apply_RefusesUnsupportedEncoding_AndLeavesFileUntouched()
    {
        using var workspace = new TestWorkspace("engine-encoding");
        var folder = workspace.CreateFolder("编码异常");
        var bytes = IniTestData.Utf32LeBom("[.ShellClassInfo]\r\n");
        var iniPath = workspace.WriteDesktopIni(folder, bytes);

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));

        Assert.Equal(IconOperationStatus.Failed, result.Status);
        Assert.Equal(bytes, File.ReadAllBytes(iniPath));
    }

    [Fact]
    public async Task BatchApply_AppliesAllFoldersInOneTransaction()
    {
        using var workspace = new TestWorkspace("engine-batch");
        var folders = new[] { "学习", "项目", "音乐" }.Select(workspace.CreateFolder).ToList();

        var requests = folders
            .Select(f => new IconApplyRequest(f, null, workspace.IconPath))
            .ToList();

        var result = await workspace.Engine.ApplyManyAsync(requests, new BatchIconOptions());

        Assert.True(result.AllSucceeded);
        foreach (var folder in folders)
        {
            Assert.True(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
        }

        var transaction = await workspace.Transactions.GetAsync(result.TransactionId);
        Assert.NotNull(transaction);
        Assert.Equal(TransactionState.Applied, transaction!.State);
        Assert.Equal(3, transaction.Items.Count);
        Assert.All(transaction.Items, item => Assert.False(string.IsNullOrEmpty(item.SnapshotId)));
    }

    [Fact]
    public async Task BatchApply_WithRollbackOnFailure_RestoresSuccessfulItems()
    {
        using var workspace = new TestWorkspace("engine-batch-rollback");
        var first = workspace.CreateFolder("首个");
        var second = workspace.CreateFolder("第二个");
        var missing = Path.Combine(workspace.DesktopRoot, "不存在");

        var requests = new List<IconApplyRequest>
        {
            new(first, null, workspace.IconPath),
            new(missing, null, workspace.IconPath),
            new(second, null, workspace.IconPath),
        };

        var result = await workspace.Engine.ApplyManyAsync(requests, new BatchIconOptions(RollbackOnFailure: true));

        Assert.Contains(result.Items, i => i.Status == IconOperationStatus.Failed);
        Assert.Contains(result.Items, i => i.Status == IconOperationStatus.RolledBack);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(first)));
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(second)));

        var transaction = await workspace.Transactions.GetAsync(result.TransactionId);
        Assert.NotNull(transaction);
        Assert.Equal(TransactionState.RolledBack, transaction!.State);
    }

    [Fact]
    public async Task ResetToDefault_RemovesIconKeysButKeepsOtherSettings()
    {
        using var workspace = new TestWorkspace("engine-reset");
        var folder = workspace.CreateFolder("重置");
        workspace.WriteDesktopIni(
            folder,
            IniTestData.Utf16LeBom(
                "[.ShellClassInfo]\r\nInfoTip=保留提示\r\nIconResource=C:\\old.ico,0\r\n"));

        var reset = await workspace.Engine.ResetToDefaultAsync(new IconResetRequest(folder, null));

        Assert.True(reset.Succeeded, reset.Message);
        var document = IniDocument.Parse(File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
        Assert.Null(document.GetValue(".ShellClassInfo", "IconResource"));
        Assert.Equal("保留提示", document.GetValue(".ShellClassInfo", "InfoTip"));

        var undo = await workspace.Engine.RestoreTransactionAsync(reset.TransactionId!.Value);
        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded);

        var restored = IniDocument.Parse(File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
        Assert.Equal(@"C:\old.ico,0", restored.GetValue(".ShellClassInfo", "IconResource"));
    }

    [Fact]
    public async Task Apply_WhenIconFileMissing_FailsSafely()
    {
        using var workspace = new TestWorkspace("engine-missing-icon");
        var folder = workspace.CreateFolder("图标缺失");
        workspace.CreateFileIn(folder, "a.txt", "a");

        var result = await workspace.Engine.ApplyAsync(
            new IconApplyRequest(folder, null, Path.Combine(workspace.DataRoot, "no-such.ico")));

        Assert.Equal(IconOperationStatus.UnsafeTarget, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(folder)));
    }

    [Fact]
    public async Task SnapshotStore_RejectsUnsafeIdentifiers()
    {
        using var workspace = new TestWorkspace("engine-snapshot-id");

        Assert.Null(await workspace.Snapshots.GetAsync("../../evil"));
        Assert.Null(await workspace.Snapshots.GetAsync("not-a-guid"));
    }
}