using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Windows.Icons;
using WoollyDesk.Windows.Support;

namespace WoollyDesk.Windows.Scanning;

/// <summary>
/// 只读扫描当前用户桌面第一层文件夹。不写入、不移动、不删除任何用户文件。
/// </summary>
public sealed class WindowsDesktopScanner : IDesktopScanner
{
    private readonly IDesktopPathProvider _desktopPathProvider;
    private readonly IClock _clock;
    private readonly ILogger<WindowsDesktopScanner> _logger;

    public WindowsDesktopScanner(
        IDesktopPathProvider desktopPathProvider,
        IClock clock,
        ILogger<WindowsDesktopScanner> logger)
    {
        _desktopPathProvider = desktopPathProvider;
        _clock = clock;
        _logger = logger;
    }

    public Task<ScanResult> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanCore(cancellationToken), cancellationToken);

    private ScanResult ScanCore(CancellationToken cancellationToken)
    {
        var desktopPath = _desktopPathProvider.GetDesktopPath();
        var folders = new List<DesktopFolder>();
        var issues = new List<ScanIssue>();

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Simple,
        };

        var directories = new List<string>();
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(desktopPath, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                directories.Add(directory);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _logger.LogWarning(ex, "桌面枚举未完成：{Path}", desktopPath);
            issues.Add(new ScanIssue(desktopPath, "ENUM_FAILED", ex.Message));
        }

        foreach (var directory in directories.OrderBy(static d => d, StringComparer.CurrentCultureIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var name = Path.GetFileName(directory);
            if (!PathSafety.IsSafeDesktopFolderName(name))
            {
                issues.Add(new ScanIssue(directory, "UNSAFE_NAME", "文件夹名称包含不安全字符，已跳过。"));
                continue;
            }

            var probe = WindowsFolderInspector.Probe(directory);
            if (!probe.Exists)
            {
                issues.Add(new ScanIssue(directory, "MISSING", probe.Error ?? "文件夹已不存在。"));
                continue;
            }

            if (!probe.IsDirectory)
            {
                continue;
            }

            var access = probe.AccessDenied
                ? FolderAccessState.AccessDenied
                : probe.IsReparsePoint
                    ? FolderAccessState.ReparsePoint
                    : probe.Identity is null
                        ? FolderAccessState.AccessDenied
                        : FolderAccessState.Accessible;

            var iniRead = DesktopIniReader.TryRead(directory, out var iniState, out var iniError);
            if (!iniRead)
            {
                issues.Add(new ScanIssue(directory, "DESKTOP_INI_UNREADABLE", iniError ?? "desktop.ini 无法读取。"));
            }

            folders.Add(new DesktopFolder(
                Name: name,
                FullPath: directory,
                Identity: probe.Identity,
                IsReparsePoint: probe.IsReparsePoint,
                Access: access,
                CurrentIcon: iniRead ? iniState.Icon : null,
                HasDesktopIni: iniRead && iniState.Exists,
                LastWriteUtc: TryGetLastWrite(directory),
                Error: probe.Error ?? (iniRead ? null : iniError)));
        }

        return new ScanResult(desktopPath, folders, issues, _clock.UtcNow);
    }

    private static DateTimeOffset? TryGetLastWrite(string directory)
    {
        try
        {
            return new DateTimeOffset(Directory.GetLastWriteTimeUtc(directory), TimeSpan.Zero);
        }
        catch (Exception)
        {
            return null;
        }
    }
}