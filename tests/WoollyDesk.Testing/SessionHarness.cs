using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.History;
using WoollyDesk.Application.Icons;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Windows.Scanning;

namespace WoollyDesk.Testing;

public sealed class FixedDesktopPathProvider(string path) : IDesktopPathProvider
{
    public string GetDesktopPath() => path;
}

public sealed record SessionHarness(
    DesktopSession Session,
    WindowsDesktopScanner Scanner,
    FileSystemThemeRepository Themes,
    IconApplicationService Icons,
    HistoryService History,
    SqliteFolderMetadataRepository Folders,
    SqliteAppSettingsRepository Settings);

public static class SessionHarnessFactory
{
    public static SessionHarness Create(TestWorkspace workspace, string? desktopPath = null)
    {
        var provider = new FixedDesktopPathProvider(desktopPath ?? workspace.DesktopRoot);
        var scanner = new WindowsDesktopScanner(
            provider,
            new SystemClock(),
            NullLogger<WindowsDesktopScanner>.Instance);

        var database = new SqliteWoollyDatabase(workspace.Paths, NullLogger<SqliteWoollyDatabase>.Instance);
        var folders = new SqliteFolderMetadataRepository(
            database,
            NullLogger<SqliteFolderMetadataRepository>.Instance);
        var settings = new SqliteAppSettingsRepository(
            database,
            NullLogger<SqliteAppSettingsRepository>.Instance);
        var themes = new FileSystemThemeRepository(workspace.Paths);
        var icons = new IconApplicationService(
            workspace.Engine,
            themes,
            NullLogger<IconApplicationService>.Instance);
        var history = new HistoryService(
            workspace.Transactions,
            workspace.Snapshots,
            NullLogger<HistoryService>.Instance);
        var session = new DesktopSession(
            scanner,
            folders,
            settings,
            themes,
            icons,
            NullLogger<DesktopSession>.Instance);

        return new SessionHarness(session, scanner, themes, icons, history, folders, settings);
    }
}