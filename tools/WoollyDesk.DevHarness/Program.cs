using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Recovery;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.Icons;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Scanning;
using WoollyDesk.Windows.Shell;

namespace WoollyDesk.DevHarness;

/// <summary>
/// 开发者验证工具：只对显式指定的沙箱目录执行真实图标写入，
/// 默认拒绝操作真实桌面，用于验证 V0.1 安全引擎。
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "scan":
                    return await ScanAsync();

                case "apply":
                    return await ApplyAsync(args);

                case "undo":
                    return await UndoAsync(args);

                case "recover":
                    return await RecoverAsync(args);

                case "verify-theme":
                    return VerifyTheme(args);

                case "demo":
                    return await PrepareDemoAsync(args);

                default:
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("错误：" + ex.Message);
            return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("WoollyDesk 开发验证工具");
        Console.WriteLine("  scan                              只读扫描当前用户桌面（不写入）");
        Console.WriteLine("  apply <沙箱根> <文件夹> <图标.ico> [数据目录]");
        Console.WriteLine("                                    在沙箱内应用图标并打印事务信息");
        Console.WriteLine("  undo  <沙箱根> <事务ID> [数据目录]  按事务恢复原始配置");
        Console.WriteLine("  recover <沙箱根> [数据目录]         执行启动恢复");
        Console.WriteLine("  verify-theme <主题目录>             校验主题资产（不安装）");
        Console.WriteLine("  demo <沙箱根> <数据目录>            为沙箱准备分类与应用图标，供 UI 验收");
    }

    private static async Task<int> ScanAsync()
    {
        var provider = new KnownFolderDesktopPathProvider();
        var scanner = new WindowsDesktopScanner(provider, new SystemClock(), NullLogger<WindowsDesktopScanner>.Instance);
        var result = await scanner.ScanAsync();

        Console.WriteLine($"桌面路径：{result.DesktopPath}");
        Console.WriteLine($"扫描时间（UTC）：{result.ScannedAtUtc:O}");
        Console.WriteLine($"文件夹数量：{result.Folders.Count}");

        foreach (var folder in result.Folders)
        {
            var icon = folder.CurrentIcon is null ? "-" : folder.CurrentIcon.IconPath;
            Console.WriteLine($"  [{folder.Access}] {folder.Name} | {folder.FullPath} | 图标：{icon}");
        }

        foreach (var issue in result.Issues)
        {
            Console.WriteLine($"  问题：{issue.Code} {issue.FullPath} {issue.Message}");
        }

        return 0;
    }

    private static async Task<int> ApplyAsync(string[] args)
    {
        if (args.Length < 4)
        {
            PrintUsage();
            return 1;
        }

        var sandboxRoot = Path.GetFullPath(args[1]);
        var folderPath = Path.GetFullPath(args[2]);
        var iconPath = Path.GetFullPath(args[3]);

        var realDesktop = new KnownFolderDesktopPathProvider().GetDesktopPath();
        if (string.Equals(
                Path.TrimEndingDirectorySeparator(sandboxRoot),
                Path.TrimEndingDirectorySeparator(realDesktop),
                StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("安全拒绝：默认禁止对真实桌面执行写入。请使用专用沙箱目录。");
            return 3;
        }

        var services = CreateServices(sandboxRoot, args.Length >= 5 ? args[4] : null);
        var result = await services.Engine.ApplyAsync(new IconApplyRequest(folderPath, null, iconPath));

        Console.WriteLine($"状态：{result.Status}");
        Console.WriteLine($"消息：{result.Message ?? "-"}");
        Console.WriteLine($"事务：{result.TransactionId?.ToString("N") ?? "-"}");
        Console.WriteLine($"快照：{result.SnapshotId ?? "-"}");

        var state = DesktopIniReader.Read(folderPath);
        Console.WriteLine($"当前图标：{(state.Icon is null ? "默认" : state.Icon.IconPath)}");

        return result.Succeeded ? 0 : 4;
    }

    private static async Task<int> UndoAsync(string[] args)
    {
        if (args.Length < 3 || !Guid.TryParseExact(args[2], "N", out var transactionId))
        {
            PrintUsage();
            return 1;
        }

        var sandboxRoot = Path.GetFullPath(args[1]);
        var services = CreateServices(sandboxRoot, args.Length >= 4 ? args[3] : null);
        var result = await services.Engine.RestoreTransactionAsync(transactionId);
        if (result is null)
        {
            Console.WriteLine("未找到事务。");
            return 4;
        }

        foreach (var item in result.Items)
        {
            Console.WriteLine($"{item.Status} {item.FolderPath} {item.Message}");
        }

        return result.AllSucceeded ? 0 : 4;
    }

    private static async Task<int> RecoverAsync(string[] args)
    {
        if (args.Length < 2)
        {
            PrintUsage();
            return 1;
        }

        var sandboxRoot = Path.GetFullPath(args[1]);
        var services = CreateServices(sandboxRoot, args.Length >= 3 ? args[2] : null);
        var service = new TransactionRecoveryService(
            services.Transactions,
            services.Engine,
            new SystemClock(),
            NullLogger<TransactionRecoveryService>.Instance);

        var report = await service.RecoverAsync();
        Console.WriteLine($"处理事务：{report.TransactionsProcessed}");
        Console.WriteLine($"已恢复：{report.ItemsRestored}，跳过：{report.ItemsSkipped}，失败：{report.ItemsFailed}");

        foreach (var item in report.Items)
        {
            Console.WriteLine($"  {item.FolderPath} 恢复={item.Restored} {item.Message}");
        }

        return report.NeedsAttention ? 4 : 0;
    }

    private static int VerifyTheme(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[1]))
        {
            PrintUsage();
            return 1;
        }

        var root = Path.GetFullPath(args[1]);
        var manifest = ThemeManifestFile.TryLoad(root, out var error);
        if (manifest is null)
        {
            Console.WriteLine("清单读取失败：" + error);
            return 4;
        }

        var errors = ThemeValidator.Validate(manifest, root);
        Console.WriteLine($"主题：{manifest.Name} ({manifest.Id}) {manifest.Version}");
        Console.WriteLine($"分类：{manifest.Categories.Count}");

        foreach (var (key, relative) in manifest.Categories)
        {
            var ico = IcoValidator.Inspect(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            Console.WriteLine($"  {key}: {(ico.IsValid ? "OK" : "无效")} {string.Join(",", ico.Sizes)} {ico.Error}");
        }

        foreach (var message in errors)
        {
            Console.WriteLine("错误：" + message);
        }

        return errors.Count == 0 ? 0 : 4;
    }

    private static async Task<int> PrepareDemoAsync(string[] args)
    {
        if (args.Length < 3)
        {
            PrintUsage();
            return 1;
        }

        var sandboxRoot = Path.GetFullPath(args[1]);
        var dataDirectory = Path.GetFullPath(args[2]);

        var realDesktop = new KnownFolderDesktopPathProvider().GetDesktopPath();
        if (string.Equals(
                Path.TrimEndingDirectorySeparator(sandboxRoot),
                Path.TrimEndingDirectorySeparator(realDesktop),
                StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("安全拒绝：演示模式不允许指向真实桌面。");
            return 3;
        }

        var paths = new AppPaths(dataDirectory);
        paths.EnsureCreated();

        var seeder = new BuiltInThemeSeeder(paths, NullLogger<BuiltInThemeSeeder>.Instance);
        var themeRoot = Path.Combine(AppContext.BaseDirectory, "Resources", "themes", "woolly-cottage");
        var installed = await seeder.EnsureInstalledAsync(themeRoot);

        if (installed is null)
        {
            Console.Error.WriteLine("内置主题安装失败。");
            return 4;
        }

        var database = new SqliteWoollyDatabase(paths, NullLogger<SqliteWoollyDatabase>.Instance);
        var folders = new SqliteFolderMetadataRepository(database, NullLogger<SqliteFolderMetadataRepository>.Instance);
        var settings = new SqliteAppSettingsRepository(database, NullLogger<SqliteAppSettingsRepository>.Instance);
        var themes = new FileSystemThemeRepository(paths);
        var journal = new IconTransactionJournal(paths, NullLogger<IconTransactionJournal>.Instance);
        var snapshots = new FileSystemIconSnapshotStore(paths, NullLogger<FileSystemIconSnapshotStore>.Instance);
        var transactions = new SqliteIconTransactionRepository(
            database,
            journal,
            NullLogger<SqliteIconTransactionRepository>.Instance);
        var engine = new WindowsIconEngine(
            snapshots,
            transactions,
            new DesktopOperationScope(sandboxRoot),
            new ShellNotifier(),
            new SystemClock(),
            NullLogger<WindowsIconEngine>.Instance);
        var scanner = new WindowsDesktopScanner(
            new StaticDesktopPathProvider(sandboxRoot),
            new SystemClock(),
            NullLogger<WindowsDesktopScanner>.Instance);
        var icons = new IconApplicationService(engine, themes, NullLogger<IconApplicationService>.Instance);
        var session = new DesktopSession(
            scanner,
            folders,
            settings,
            themes,
            icons,
            NullLogger<DesktopSession>.Instance);

        await session.InitializeAsync();
        var snapshot = await session.ScanAsync();

        CategoryId[] rotation =
        [
            CategoryId.Study,
            CategoryId.Games,
            CategoryId.Project,
            CategoryId.Collection,
            CategoryId.Temporary,
            CategoryId.Documents,
            CategoryId.Tools,
            CategoryId.Music,
            CategoryId.Video,
            CategoryId.Art,
        ];

        var index = 0;
        foreach (var folder in session.Folders.Where(static f => f.CanApply))
        {
            await session.SetCategoryAsync(folder.FolderId, DemoCategoryFor(folder.Name, rotation, index++));
        }

        var matched = session.Folders.Where(static f => f.CanApply && f.Category is not null).ToList();
        if (matched.Count == 0)
        {
            Console.WriteLine("沙箱内没有可应用的文件夹。");
            return 4;
        }

        var result = await session.ApplyAsync(matched.Select(static f => f.FolderId).ToList(), rollbackOnFailure: true);
        var refreshed = await session.ScanAsync();

        Console.WriteLine($"沙箱：{snapshot.DesktopPath}");
        Console.WriteLine($"文件夹：{refreshed.Folders.Count}，已应用：{refreshed.AppliedCount}");
        Console.WriteLine($"应用结果：成功 {result.Items.Count(static i => i.Status == IconOperationStatus.Succeeded)} 个");
        foreach (var folder in refreshed.Folders)
        {
            Console.WriteLine($"  {folder.Name} | 分类={folder.Category} | 主题图标={folder.UsesCurrentThemeIcon} | {folder.CurrentIcon?.IconPath}");
        }

        return result.AllSucceeded ? 0 : 4;
    }

    private static CategoryId DemoCategoryFor(string name, CategoryId[] rotation, int index)
    {
        if (name.Contains("课程", StringComparison.Ordinal) || name.Contains("学习", StringComparison.Ordinal))
        {
            return CategoryId.Study;
        }

        if (name.Contains("游戏", StringComparison.Ordinal))
        {
            return CategoryId.Games;
        }

        if (name.Contains("项目", StringComparison.Ordinal))
        {
            return CategoryId.Project;
        }

        if (name.Contains("下载", StringComparison.Ordinal) || name.Contains("收藏", StringComparison.Ordinal))
        {
            return CategoryId.Collection;
        }

        if (name.Contains("临时", StringComparison.Ordinal))
        {
            return CategoryId.Temporary;
        }

        if (name.Contains("照片", StringComparison.Ordinal) || name.Contains("图片", StringComparison.Ordinal))
        {
            return CategoryId.Art;
        }

        if (name.Contains("音乐", StringComparison.Ordinal))
        {
            return CategoryId.Music;
        }

        if (name.Contains("视频", StringComparison.Ordinal))
        {
            return CategoryId.Video;
        }

        if (name.Contains("文档", StringComparison.Ordinal))
        {
            return CategoryId.Documents;
        }

        if (name.Contains("工具", StringComparison.Ordinal) || name.Contains("软件", StringComparison.Ordinal))
        {
            return CategoryId.Tools;
        }

        return rotation[index % rotation.Length];
    }

    private sealed record HarnessServices(WindowsIconEngine Engine, IIconTransactionRepository Transactions);

    private static HarnessServices CreateServices(string sandboxRoot, string? dataDirectory)
    {
        var paths = new AppPaths(dataDirectory ?? Path.Combine(sandboxRoot, ".woollydesk-data"));
        paths.EnsureCreated();

        var database = new SqliteWoollyDatabase(paths, NullLogger<SqliteWoollyDatabase>.Instance);
        var journal = new IconTransactionJournal(paths, NullLogger<IconTransactionJournal>.Instance);
        var snapshots = new FileSystemIconSnapshotStore(paths, NullLogger<FileSystemIconSnapshotStore>.Instance);
        var transactions = new SqliteIconTransactionRepository(
            database,
            journal,
            NullLogger<SqliteIconTransactionRepository>.Instance);

        var engine = new WindowsIconEngine(
            snapshots,
            transactions,
            new DesktopOperationScope(sandboxRoot),
            new ShellNotifier(),
            new SystemClock(),
            NullLogger<WindowsIconEngine>.Instance);

        return new HarnessServices(engine, transactions);
    }
}