using System.IO;
using System.Net.Http;
using System.Threading;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using WoollyDesk.App.Services;
using WoollyDesk.App.ViewModels;
using WoollyDesk.Application.Creator;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.History;
using WoollyDesk.Application.Icons;
using WoollyDesk.Application.Matching;
using WoollyDesk.Application.Recovery;
using WoollyDesk.Application.Seasons;
using WoollyDesk.Application.Updates;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Notes;
using WoollyDesk.Infrastructure.Ai;
using WoollyDesk.Infrastructure.Creator;
using WoollyDesk.Infrastructure.Imaging;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Infrastructure.Updates;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Scanning;
using WoollyDesk.Windows.Shell;

namespace WoollyDesk.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private ILogger<App>? _logger;
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, "WoollyDesk.App.Instance", out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "绒绒桌面已在运行，请使用任务栏或托盘中的现有窗口。",
                "绒绒桌面",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var paths = AppPaths.CreateDefault();

#if DEBUG
        // 仅开发版：允许通过环境变量把界面指向隔离沙箱，便于 UI 验收，不触及真实桌面。
        var dataOverride = Environment.GetEnvironmentVariable("WOLLYDESK_DATA_OVERRIDE");
        if (!string.IsNullOrWhiteSpace(dataOverride) && PathSafety.IsLocalAbsolutePath(dataOverride))
        {
            paths = new AppPaths(dataOverride);
        }
#endif

        paths.EnsureCreated();

        // 分类目录必须在任何 ViewModel 构造前载入，保证自定义分类出现在所有页面。
        var customCategoryStore = new FileSystemCustomCategoryStore(paths);
        var customCategories = customCategoryStore.LoadAsync().GetAwaiter().GetResult();
        CategoryCatalog.SetCustomCategories(customCategories);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(paths.LogDirectory, "woollydesk-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder
            .ClearProviders()
            .AddSerilog(Log.Logger, dispose: false)
            .SetMinimumLevel(LogLevel.Information));

        services.AddSingleton(paths);
        services.AddSingleton<SqliteWoollyDatabase>();
        services.AddSingleton<IconTransactionJournal>();
        services.AddSingleton<IIconSnapshotStore, FileSystemIconSnapshotStore>();
        services.AddSingleton<IIconTransactionRepository, SqliteIconTransactionRepository>();
        services.AddSingleton<IDesktopPathProvider>(_ =>
        {
#if DEBUG
            var desktopOverride = Environment.GetEnvironmentVariable("WOLLYDESK_DESKTOP_OVERRIDE");
            if (!string.IsNullOrWhiteSpace(desktopOverride) &&
                PathSafety.IsLocalAbsolutePath(desktopOverride) &&
                Directory.Exists(desktopOverride))
            {
                Log.Warning("开发模式：桌面路径被覆盖为 {Path}", desktopOverride);
                return new StaticDesktopPathProvider(desktopOverride);
            }
#endif
            return new KnownFolderDesktopPathProvider();
        });
        services.AddSingleton<IOperationScope>(sp =>
            new DesktopOperationScope(sp.GetRequiredService<IDesktopPathProvider>()));
        services.AddSingleton<IShellNotifier, ShellNotifier>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IDesktopScanner, WindowsDesktopScanner>();
        services.AddSingleton<IIconEngine, WindowsIconEngine>();
        services.AddSingleton<IThemeRepository, FileSystemThemeRepository>();
        services.AddSingleton<IThemeInstaller, SecureZipThemeInstaller>();
        services.AddSingleton<BuiltInThemeSeeder>();
        services.AddSingleton<IThemeRemovalService, FileSystemThemeRemovalService>();
        services.AddSingleton<IconQualityAnalyzer>();
        services.AddSingleton<ImageNormalizer>();
        services.AddSingleton<MultiSizeIcoEncoder>();
        services.AddSingleton<ICreatorImageService, CreatorImageService>();
        services.AddSingleton<ICreatorDraftStore, FileSystemCreatorDraftStore>();
        services.AddSingleton<ICreatorThemePackager, CreatorThemePackager>();
        services.AddSingleton<IPersonalIconLibraryStore, FileSystemPersonalIconLibraryStore>();
        services.AddSingleton<ICustomCategoryStore>(customCategoryStore);
        services.AddSingleton<CreatorStudioService>();
        services.AddSingleton<PersonalIconLibraryService>();
        services.AddSingleton<TransactionRecoveryService>();
        services.AddSingleton<IconApplicationService>();
        services.AddSingleton<IFolderMetadataRepository, SqliteFolderMetadataRepository>();
        services.AddSingleton<IAppSettingsRepository, SqliteAppSettingsRepository>();
        services.AddSingleton<IDesktopNoteStore, FileSystemDesktopNoteStore>();
        services.AddSingleton(sp => new DesktopWidget("桌面便签", "\uE70B",
            () => new Views.DesktopNoteWindow(sp.GetRequiredService<IDesktopNoteStore>())));
        services.AddSingleton<DesktopSession>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton(_ => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
        services.AddSingleton<IAiProviderClient, AiProviderClient>();
        services.AddSingleton<IAiProviderConfigRepository, SqliteAiProviderConfigRepository>();
        services.AddSingleton<ICredentialStore, DpapiCredentialStore>();
        services.AddSingleton<LocalCategoryRuleEngine>();
        services.AddSingleton<AiMatchingService>();
        services.AddSingleton<IAutoStartService, RegistryAutoStartService>();
        services.AddSingleton<IDesktopIconSizeService, WindowsDesktopIconSizeService>();
        services.AddSingleton<DesktopIconSizeManager>();
        services.AddSingleton<SeasonThemeService>();
        services.AddSingleton<IUpdateFeed, GitHubReleaseFeed>();
        services.AddSingleton(sp => new UpdateCheckService(
            sp.GetRequiredService<IUpdateFeed>(),
            sp.GetRequiredService<IAppSettingsRepository>(),
            typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
            sp.GetRequiredService<ILogger<UpdateCheckService>>()));
        services.AddSingleton<RuntimeController>();
        services.AddSingleton<SeasonSettingsViewModel>();
        services.AddSingleton<RuntimeSettingsViewModel>();
        services.AddSingleton<UpdateSettingsViewModel>();
        services.AddSingleton<DesktopIconSizeViewModel>();
        services.AddSingleton<IconPreviewService>();
        services.AddSingleton<IDialogService, WpfDialogService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton(new DesktopWidget("专注钟", "\uE916", () => new Views.FocusTimerWindow()));
        services.AddSingleton<OverviewViewModel>();
        services.AddSingleton<DesktopViewModel>();
        services.AddSingleton<AiMatchViewModel>();
        services.AddSingleton<ThemeCenterViewModel>();
        services.AddSingleton<CreatorStudioViewModel>();
        services.AddSingleton<PreviewViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        _services = services.BuildServiceProvider();
        _logger = _services.GetRequiredService<ILogger<App>>();

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;

        var runtime = _services.GetRequiredService<RuntimeController>();
        runtime.AttachWindow(window);
        window.Closing += (_, args) =>
        {
            if (runtime.ShouldHideOnClose)
            {
                args.Cancel = true;
                window.Hide();
                runtime.NotifyHiddenToTray();
            }
        };

        SessionEnding += (_, _) => runtime.PrepareForExit();

        window.Show();

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        if (_services is null)
        {
            return;
        }

        try
        {
            var seeder = _services.GetRequiredService<BuiltInThemeSeeder>();
            var resources = Path.Combine(AppContext.BaseDirectory, "Resources", "themes");
            foreach (var themeId in BuiltInThemes.Ids)
            {
                await seeder.EnsureInstalledAsync(Path.Combine(resources, themeId), themeId);
            }

            var recovery = await _services.GetRequiredService<TransactionRecoveryService>().RecoverAsync();
            if (recovery.NeedsAttention)
            {
                _logger?.LogWarning(
                    "启动恢复需要关注：恢复 {Restored} 项，失败 {Failed} 项。",
                    recovery.ItemsRestored,
                    recovery.ItemsFailed);
            }

            await _services.GetRequiredService<MainViewModel>().InitializeAsync();
            await _services.GetRequiredService<RuntimeController>().InitializeAsync();
            await CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "应用初始化失败。");
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_services is null)
        {
            return;
        }

        try
        {
            var updates = _services.GetRequiredService<UpdateCheckService>();
            var result = await updates.CheckOnStartupAsync();

            if (result is not { HasUpdate: true } || result.Release is null)
            {
                return;
            }

            if (!await updates.ShouldNotifyAsync(result))
            {
                return;
            }

#if DEBUG
            // 仅开发版：UI 自动化验收时可抑制启动弹窗，仍保留手动检查结果。
            if (string.Equals(
                    Environment.GetEnvironmentVariable("WOLLYDESK_UPDATE_NO_PROMPT"),
                    "1",
                    StringComparison.Ordinal))
            {
                return;
            }
#endif

            var release = result.Release;
            var dialogs = _services.GetRequiredService<IDialogService>();
            var open = dialogs.Confirm(
                "发现新版本",
                $"发现 WoollyDesk v{release.VersionText}（当前 v{result.CurrentVersion}）。\n\n" +
                $"{release.Title}\n\n" +
                "是否打开发布页查看更新内容？更新不会自动下载或安装。");

            await updates.MarkNotifiedAsync(release.VersionText);

            if (open && !UpdateLinkLauncher.TryOpen(release.ReleasePageUrl, out var error))
            {
                dialogs.ShowError("打开发布页", error ?? "链接不可用。");
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "启动时检查更新失败。");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        Log.CloseAndFlush();

        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 互斥量不属于当前线程时忽略。
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}