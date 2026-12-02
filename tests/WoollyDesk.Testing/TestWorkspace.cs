using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Shell;

namespace WoollyDesk.Testing;

public sealed class RecordingShellNotifier : IShellNotifier
{
    private readonly List<string> _paths = [];

    public IReadOnlyList<string> Paths => _paths;

    public void NotifyFolderChanged(string folderPath) => _paths.Add(folderPath);
}

public static class IniTestData
{
    static IniTestData()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static byte[] Utf16LeBom(string text) => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)];

    public static byte[] Utf8Bom(string text) => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)];

    public static byte[] Utf8NoBom(string text) => Encoding.UTF8.GetBytes(text);

    public static byte[] AnsiGbk(string text) => Encoding.GetEncoding(936).GetBytes(text);

    public static byte[] Utf32LeBom(string text) => [0xFF, 0xFE, 0x00, 0x00, .. Encoding.UTF32.GetBytes(text)];
}

/// <summary>
/// 完整的测试运行环境：隔离桌面根目录、私有数据目录、真实引擎 / 仓储 / 快照存储。
/// </summary>
public sealed class TestWorkspace : IDisposable
{
    private readonly TemporaryDirectory _temp;

    public TestWorkspace(string? label = null)
    {
        _temp = new TemporaryDirectory(label ?? "workspace");
        DesktopRoot = _temp.CreateDirectory("desktop");
        DataRoot = _temp.CreateDirectory("data");

        Paths = new AppPaths(DataRoot);
        Paths.EnsureCreated();

        IconPath = Path.Combine(DataRoot, "icons", "folder_study.ico");
        TestIcons.WriteIco(IconPath);

        RebuildServices();
    }

    public string DesktopRoot { get; }

    public string DataRoot { get; }

    public AppPaths Paths { get; }

    public string IconPath { get; }

    public RecordingShellNotifier Shell { get; } = new();

    public WindowsIconEngine Engine { get; private set; } = null!;

    public IIconSnapshotStore Snapshots { get; private set; } = null!;

    public IIconTransactionRepository Transactions { get; private set; } = null!;

    public IconTransactionJournal Journal { get; private set; } = null!;

    public string TempRoot => _temp.Path;

    public void RebuildServices()
    {
        var database = new SqliteWoollyDatabase(Paths, NullLogger<SqliteWoollyDatabase>.Instance);
        Journal = new IconTransactionJournal(Paths, NullLogger<IconTransactionJournal>.Instance);
        Snapshots = new FileSystemIconSnapshotStore(Paths, NullLogger<FileSystemIconSnapshotStore>.Instance);
        Transactions = new SqliteIconTransactionRepository(
            database,
            Journal,
            NullLogger<SqliteIconTransactionRepository>.Instance);
        Engine = new WindowsIconEngine(
            Snapshots,
            Transactions,
            new DesktopOperationScope(DesktopRoot),
            Shell,
            new SystemClock(),
            NullLogger<WindowsIconEngine>.Instance);
    }

    /// <summary>模拟数据库损坏：删除 WAL 并把主库文件替换为垃圾数据。</summary>
    public void CorruptDatabase()
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = Paths.DatabasePath + suffix;
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 测试辅助。
            }
        }

        File.WriteAllText(Paths.DatabasePath, "this-is-not-a-sqlite-database");
    }

    public string CreateFolder(string name)
    {
        var path = Path.Combine(DesktopRoot, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public string CreateFileIn(string folder, string relativePath, string content) =>
        CreateFileIn(folder, relativePath, Encoding.UTF8.GetBytes(content));

    public string CreateFileIn(string folder, string relativePath, byte[] content)
    {
        var path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public string WriteDesktopIni(string folder, byte[] bytes)
    {
        var path = Path.Combine(folder, "desktop.ini");
        File.WriteAllBytes(path, bytes);
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);
        return path;
    }

    /// <summary>
    /// 覆盖已有 desktop.ini。Windows 不允许直接以写方式打开 Hidden+System 文件，
    /// 因此先恢复普通属性再写入，最后还原图标配置文件的属性。
    /// </summary>
    public string OverwriteDesktopIni(string folder, byte[] bytes)
    {
        var path = Path.Combine(folder, "desktop.ini");
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        File.WriteAllBytes(path, bytes);
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);
        return path;
    }

    public string CreateOutsideFolder(string name)
    {
        var path = Path.Combine(_temp.Path, "outside", name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>安装一个最小测试主题（仅 study 分类），返回安装目录。</summary>
    public string InstallTestTheme(string themeId = "test-theme", string version = "1.0.0")
    {
        var root = Path.Combine(Paths.ThemesDirectory, themeId, version);
        var icons = Path.Combine(root, "icons");
        Directory.CreateDirectory(icons);
        TestIcons.WriteIco(Path.Combine(icons, "folder_study.ico"));

        var manifest = new Domain.Themes.ThemeManifest
        {
            SchemaVersion = "1.0",
            Id = themeId,
            Name = "测试主题 " + themeId,
            Version = version,
            Author = "tests",
            Categories = new Dictionary<string, string>
            {
                ["study"] = "icons/folder_study.ico",
            },
        };

        Infrastructure.Themes.ThemeManifestFile.Save(root, manifest);
        return root;
    }

    public string CreateJunction(string linkName, string targetPath)
    {
        var linkPath = Path.Combine(DesktopRoot, linkName);
        AssertSafeCmdArgument(linkPath);
        AssertSafeCmdArgument(targetPath);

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
        startInfo.ArgumentList.Add(linkPath);
        startInfo.ArgumentList.Add(targetPath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 mklink。");

        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(10000);

        if (process.ExitCode != 0 || !Directory.Exists(linkPath))
        {
            throw new InvalidOperationException("无法创建目录联接：" + output);
        }

        return linkPath;
    }

    /// <summary>cmd.exe 会二次解析命令行：拒绝可能破坏 quoting 的元字符。</summary>
    private static void AssertSafeCmdArgument(string value)
    {
        if (value.AsSpan().IndexOfAny("\"&|<>^%\r\n") >= 0)
        {
            throw new ArgumentException("测试路径包含 cmd 元字符：" + value);
        }
    }

    public void Dispose() => _temp.Dispose();
}