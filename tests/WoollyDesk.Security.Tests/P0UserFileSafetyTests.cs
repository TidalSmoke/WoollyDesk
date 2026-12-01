using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Recovery;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using Xunit;

namespace WoollyDesk.Security.Tests;

/// <summary>
/// P0 安全回归：所有用例在独立临时目录执行，
/// 通过文件路径集合 + 文件数量 + SHA-256 证明用户原始内容未被改变。
/// </summary>
public sealed class P0UserFileSafetyTests
{
    [Fact]
    public async Task P0_01_ApplyIcon_DoesNotChangeUserContent()
    {
        using var workspace = new TestWorkspace("p0-apply");
        var folder = workspace.CreateFolder("2026 学年资料");
        workspace.CreateFileIn(folder, "重要报告.docx", RandomBytes(64 * 1024));
        workspace.CreateFileIn(folder, "子目录/图片 01.png", RandomBytes(32 * 1024));
        workspace.CreateFileIn(folder, "子目录/深层/笔记.txt", "中文内容");

        var before = FileManifest.Capture(folder);

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));

        Assert.True(result.Succeeded, result.Message);
        before.AssertEqual(FileManifest.Capture(folder));
        Assert.True(Directory.Exists(folder));
        Assert.True(File.Exists(Path.Combine(folder, "重要报告.docx")));
        Assert.True(File.Exists(Path.Combine(folder, "子目录", "图片 01.png")));
    }

    [Fact]
    public async Task P0_02_Undo_RestoresExactOriginalConfig_AndKeepsUserContent()
    {
        using var workspace = new TestWorkspace("p0-undo");
        var folder = workspace.CreateFolder("课程");
        workspace.CreateFileIn(folder, "作业.pdf", RandomBytes(8 * 1024));
        workspace.CreateFileIn(folder, "资料/课件.pptx", RandomBytes(16 * 1024));

        var originalIni =
            "; 用户自己写的注释\r\n" +
            "[.ShellClassInfo]\r\n" +
            "InfoTip=课程资料\r\n" +
            "IconResource=C:\\Users\\User\\old.ico,0\r\n" +
            "\r\n" +
            "[UserSection]\r\n" +
            "Keep=1\r\n";
        workspace.WriteDesktopIni(folder, IniTestData.Utf16LeBom(originalIni));
        var originalBytes = File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder));
        var originalAttributes = File.GetAttributes(DesktopIniReader.GetDesktopIniPath(folder));

        var before = FileManifest.Capture(folder);

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded, apply.Message);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded, string.Join("; ", undo.Items.Select(i => i.Message)));
        var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
        Assert.Equal(originalBytes, File.ReadAllBytes(iniPath));
        Assert.Equal(originalAttributes, File.GetAttributes(iniPath));
        before.AssertEqual(FileManifest.Capture(folder));
    }

    [Fact]
    public async Task P0_03_BatchApplyAndUndo_RestoresEveryOriginalState()
    {
        using var workspace = new TestWorkspace("p0-batch");
        var folders = new[] { "学习", "项目", "游戏", "文档" }.Select(workspace.CreateFolder).ToList();

        foreach (var folder in folders)
        {
            workspace.CreateFileIn(folder, "data.bin", RandomBytes(4096));
        }

        // 第一个与第三个文件夹原本已有 desktop.ini，其余没有。
        var originalStates = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);

        foreach (var index in new[] { 0, 2 })
        {
            var content = IniTestData.Utf16LeBom(
                $"[.ShellClassInfo]\r\nInfoTip=原有 {index}\r\nIconResource=C:\\old\\{index}.ico,0\r\n");
            workspace.WriteDesktopIni(folders[index], content);
        }

        var manifests = folders.ToDictionary(f => f, f => FileManifest.Capture(f), StringComparer.OrdinalIgnoreCase);

        foreach (var folder in folders)
        {
            var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
            originalStates[folder] = File.Exists(iniPath) ? File.ReadAllBytes(iniPath) : null;
        }

        var requests = folders
            .Select(f => new IconApplyRequest(f, null, workspace.IconPath))
            .ToList();

        var apply = await workspace.Engine.ApplyManyAsync(requests, new BatchIconOptions());
        Assert.True(apply.AllSucceeded, string.Join("; ", apply.Items.Select(i => i.Message)));

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId);

        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded, string.Join("; ", undo.Items.Select(i => i.Message)));

        foreach (var folder in folders)
        {
            var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
            var expected = originalStates[folder];

            if (expected is null)
            {
                Assert.False(File.Exists(iniPath), folder);
            }
            else
            {
                Assert.Equal(expected, File.ReadAllBytes(iniPath));
            }

            manifests[folder].AssertEqual(FileManifest.Capture(folder));
        }
    }

    [Fact]
    public async Task P0_04_ExternalConfigModification_IsNeverOverwritten()
    {
        using var workspace = new TestWorkspace("p0-external");
        var folder = workspace.CreateFolder("外部修改");
        workspace.CreateFileIn(folder, "keep.txt", "keep");

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        var iniPath = DesktopIniReader.GetDesktopIniPath(folder);
        var external = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nIconResource=C:\\external.ico,0\r\n; external\r\n");
        workspace.OverwriteDesktopIni(folder, external);

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);

        Assert.NotNull(undo);
        Assert.False(undo!.AllSucceeded);
        Assert.Equal(external, File.ReadAllBytes(iniPath));
        Assert.True(File.Exists(Path.Combine(folder, "keep.txt")));
    }

    [Fact]
    public async Task P0_05_CrashRecovery_RestoresConfigWithoutTouchingUserFiles()
    {
        using var workspace = new TestWorkspace("p0-crash");
        var folder = workspace.CreateFolder("崩溃恢复");
        workspace.CreateFileIn(folder, "用户文件.txt", "very important");
        workspace.CreateFileIn(folder, "子目录/图片.bin", RandomBytes(2048));

        var original = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=原始\r\nIconResource=C:\\old.ico,0\r\n");
        var planned = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=原始\r\nIconResource=C:\\new.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var before = FileManifest.Capture(folder);

        var transaction = await CrashSimulator.SimulateCrashAfterWriteAsync(workspace, folder, original, planned);

        var recovery = new TransactionRecoveryService(
            workspace.Transactions,
            workspace.Engine,
            new SystemClock(),
            NullLogger<TransactionRecoveryService>.Instance);

        var report = await recovery.RecoverAsync();

        Assert.Equal(1, report.ItemsRestored);
        Assert.Equal(original, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
        before.AssertEqual(FileManifest.Capture(folder));

        var stored = await workspace.Transactions.GetAsync(transaction.Id);
        Assert.Equal(TransactionState.RolledBack, stored!.State);
    }

    [Fact]
    public async Task P0_06_DatabaseCorruption_DoesNotAffectUserFilesOrRecovery()
    {
        using var workspace = new TestWorkspace("p0-db");
        var folder = workspace.CreateFolder("数据库损坏");
        workspace.CreateFileIn(folder, "资产清单.xlsx", RandomBytes(1024));

        var original = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=保留\r\nIconResource=C:\\old.ico,0\r\n");
        var planned = IniTestData.Utf16LeBom(
            "[.ShellClassInfo]\r\nInfoTip=保留\r\nIconResource=C:\\new.ico,0\r\n");
        workspace.WriteDesktopIni(folder, original);

        var before = FileManifest.Capture(folder);
        await CrashSimulator.SimulateCrashAfterWriteAsync(workspace, folder, original, planned);

        workspace.CorruptDatabase();
        workspace.RebuildServices();

        var recovery = new TransactionRecoveryService(
            workspace.Transactions,
            workspace.Engine,
            new SystemClock(),
            NullLogger<TransactionRecoveryService>.Instance);

        var report = await recovery.RecoverAsync();

        Assert.Equal(0, report.ItemsFailed);
        Assert.Equal(original, File.ReadAllBytes(DesktopIniReader.GetDesktopIniPath(folder)));
        before.AssertEqual(FileManifest.Capture(folder));
    }

    [Fact]
    public async Task P0_07_MissingIconAsset_DoesNotAffectOriginalFileAccess()
    {
        using var workspace = new TestWorkspace("p0-missing-icon");
        var folder = workspace.CreateFolder("图标丢失");
        var filePath = workspace.CreateFileIn(folder, "原始文件.dat", RandomBytes(4096));
        var originalHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(filePath)));

        var apply = await workspace.Engine.ApplyAsync(new IconApplyRequest(folder, null, workspace.IconPath));
        Assert.True(apply.Succeeded);

        File.Delete(workspace.IconPath);

        Assert.True(File.Exists(filePath));
        Assert.Equal(
            originalHash,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(filePath))));

        var undo = await workspace.Engine.RestoreTransactionAsync(apply.TransactionId!.Value);
        Assert.NotNull(undo);
        Assert.True(undo!.AllSucceeded);
        Assert.True(File.Exists(filePath));
    }

    [Fact]
    public async Task P0_08_ReparsePoint_IsNeverModified()
    {
        using var workspace = new TestWorkspace("p0-reparse");
        var realFolder = workspace.CreateFolder("真实目录");
        workspace.CreateFileIn(realFolder, "file.txt", "content");
        var before = FileManifest.Capture(realFolder);
        var junction = workspace.CreateJunction("联接", realFolder);

        var result = await workspace.Engine.ApplyAsync(new IconApplyRequest(junction, null, workspace.IconPath));

        Assert.Equal(IconOperationStatus.UnsafeTarget, result.Status);
        Assert.False(File.Exists(DesktopIniReader.GetDesktopIniPath(realFolder)));
        before.AssertEqual(FileManifest.Capture(realFolder));
        Assert.True(Directory.Exists(junction));
    }

    [Fact]
    public async Task P0_09_UnsafePaths_AreRefusedWithoutSideEffects()
    {
        using var workspace = new TestWorkspace("p0-paths");
        var outside = workspace.CreateOutsideFolder("外部");
        workspace.CreateFileIn(outside, "x.txt", "x");
        var before = FileManifest.Capture(outside);

        var results = new List<IconOperationResult>
        {
            await workspace.Engine.ApplyAsync(new IconApplyRequest(outside, null, workspace.IconPath)),
            await workspace.Engine.ApplyAsync(new IconApplyRequest("relative\\folder", null, workspace.IconPath)),
            await workspace.Engine.ApplyAsync(new IconApplyRequest(@"\\server\share\folder", null, workspace.IconPath)),
        };

        Assert.All(results, r => Assert.False(r.Succeeded));
        Assert.All(results, r => Assert.Contains(
            r.Status,
            new[] { IconOperationStatus.NotAllowed, IconOperationStatus.UnsafeTarget }));

        before.AssertEqual(FileManifest.Capture(outside));
    }

    [Fact]
    public async Task P0_10_ThemeZipTraversal_WritesNothingOutsidePrivateDirectories()
    {
        using var temp = new TemporaryDirectory("p0-zip");
        var zip = Path.Combine(temp.Path, "evil.zip");

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../../escaped.txt");
            await using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            await writer.WriteAsync("escape");
        }

        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        paths.EnsureCreated();

        var before = FileManifest.Capture(temp.Path);
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);

        var result = await installer.ImportFromZipAsync(zip);

        Assert.False(result.Success);
        Assert.False(File.Exists(Path.Combine(temp.Path, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(Directory.GetParent(temp.Path)!.FullName, "escaped.txt")));
        before.AssertEqual(FileManifest.Capture(temp.Path));
    }

    private static byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        new Random(12345 + length).NextBytes(bytes);
        return bytes;
    }
}