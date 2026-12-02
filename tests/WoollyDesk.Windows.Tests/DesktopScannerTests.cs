using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Testing;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Scanning;
using WoollyDesk.Windows.Shell;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class DesktopScannerTests
{
    private sealed class FixedDesktopPathProvider(string path) : IDesktopPathProvider
    {
        public string GetDesktopPath() => path;
    }

    private static WindowsDesktopScanner CreateScanner(string root) =>
        new(new FixedDesktopPathProvider(root), new SystemClock(), NullLogger<WindowsDesktopScanner>.Instance);

    [Fact]
    public async Task Scan_ReturnsOnlyTopLevelFolders_AndKeepsContentsUntouched()
    {
        using var temp = new TemporaryDirectory("scan");
        var root = temp.CreateDirectory("desktop");
        Directory.CreateDirectory(Path.Combine(root, "项目 Alpha"));
        Directory.CreateDirectory(Path.Combine(root, "空文件夹"));
        Directory.CreateDirectory(Path.Combine(root, "项目 Alpha", "子目录"));
        File.WriteAllText(Path.Combine(root, "note.txt"), "not a folder");
        File.WriteAllText(Path.Combine(root, "项目 Alpha", "笔记.txt"), "用户内容");

        var before = FileManifest.Capture(root);
        var result = await CreateScanner(root).ScanAsync();
        var after = FileManifest.Capture(root);

        Assert.Equal(root, result.DesktopPath);
        Assert.Equal(2, result.Folders.Count);
        Assert.Contains(result.Folders, f => f.Name == "项目 Alpha");
        Assert.Contains(result.Folders, f => f.Name == "空文件夹");
        Assert.DoesNotContain(result.Folders, f => f.Name == "note.txt");
        Assert.All(result.Folders, f => Assert.False(string.IsNullOrWhiteSpace(f.Identity?.ToString())));
        Assert.All(result.Folders, f => Assert.False(f.HasDesktopIni));
        Assert.All(result.Folders, f => Assert.Null(f.CurrentIcon));
        Assert.Empty(result.Issues);

        var diff = before.Compare(after);
        Assert.True(diff.Equal, diff.ToString());
    }

    [Fact]
    public async Task Scan_ReportsExistingCustomIcon()
    {
        using var temp = new TemporaryDirectory("scan-icon");
        var root = temp.CreateDirectory("desktop");
        var folder = Path.Combine(root, "已有图标");
        Directory.CreateDirectory(folder);

        var iconPath = Path.Combine(temp.Path, "icons", "folder_study.ico");
        TestIcons.WriteIco(iconPath);
        File.WriteAllBytes(
            Path.Combine(folder, "desktop.ini"),
            IniTestData.Utf16LeBom($"[.ShellClassInfo]\r\nIconResource={iconPath},0\r\n"));

        var result = await CreateScanner(root).ScanAsync();

        var entry = Assert.Single(result.Folders);
        Assert.True(entry.HasDesktopIni);
        Assert.NotNull(entry.CurrentIcon);
        Assert.Equal(iconPath, entry.CurrentIcon!.IconPath);
        Assert.Equal(IconConfigFormat.Resource, entry.CurrentIcon.Format);
    }

    [Fact]
    public async Task Scan_FlagsJunctionsAsReparsePoints()
    {
        using var temp = new TemporaryDirectory("scan-junction");
        var root = temp.CreateDirectory("desktop");
        var realFolder = temp.CreateDirectory("outside-real");
        var junction = Path.Combine(root, "联接");
        CreateJunction(junction, realFolder);

        var result = await CreateScanner(root).ScanAsync();

        var entry = Assert.Single(result.Folders);
        Assert.True(entry.IsReparsePoint);
        Assert.Equal(FolderAccessState.ReparsePoint, entry.Access);
    }

    [Fact]
    public async Task Scan_DoesNotThrow_OnInaccessibleFolder()
    {
        using var temp = new TemporaryDirectory("scan-deny");
        var root = temp.CreateDirectory("desktop");
        var protectedFolder = Path.Combine(root, "受保护");
        Directory.CreateDirectory(protectedFolder);

        var denied = TryDenyAccess(protectedFolder);
        try
        {
            var result = await CreateScanner(root).ScanAsync();

            var entry = Assert.Single(result.Folders);
            Assert.Equal("受保护", entry.Name);

            if (denied)
            {
                Assert.Equal(FolderAccessState.AccessDenied, entry.Access);
            }
        }
        finally
        {
            if (denied)
            {
                RemoveDeny(protectedFolder);
            }
        }
    }

    [Fact]
    public void KnownFolderDesktopPath_IsReadable()
    {
        var path = new KnownFolderDesktopPathProvider().GetDesktopPath();

        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.True(Path.IsPathFullyQualified(path));
        Assert.True(Directory.Exists(path));
    }

    private static void CreateJunction(string link, string target)
    {
        AssertSafeCmdArgument(link);
        AssertSafeCmdArgument(target);

        var startInfo = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add("mklink");
        startInfo.ArgumentList.Add("/J");
        startInfo.ArgumentList.Add(link);
        startInfo.ArgumentList.Add(target);

        using var process = Process.Start(startInfo)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit(10000);
        Assert.True(Directory.Exists(link), "无法创建测试用目录联接。");
    }

    /// <summary>cmd.exe 会二次解析命令行：拒绝可能破坏 quoting 的元字符。</summary>
    private static void AssertSafeCmdArgument(string value)
    {
        if (value.AsSpan().IndexOfAny("\"&|<>^%\r\n") >= 0)
        {
            throw new ArgumentException("测试路径包含 cmd 元字符：" + value);
        }
    }

    private static bool TryDenyAccess(string folder)
    {
        var user = Environment.UserName;
        Run("icacls", folder, "/deny", $"{user}:(OI)(CI)(RX)");
        try
        {
            _ = Directory.EnumerateFileSystemEntries(folder).ToList();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void RemoveDeny(string folder)
    {
        Run("icacls", folder, "/remove:d", Environment.UserName);
    }

    private static void Run(string fileName, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        process?.WaitForExit(10000);
    }
}