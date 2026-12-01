namespace WoollyDesk.Domain.Folders;

public enum IconConfigFormat
{
    None,
    /// <summary>现代写法：[.ShellClassInfo] IconResource=path,index</summary>
    Resource,
    /// <summary>旧版写法：IconFile=path + IconIndex=n</summary>
    Legacy,
}

public sealed record IconResourceSpec(string IconPath, int IconIndex, IconConfigFormat Format);

public enum FolderAccessState
{
    Unknown,
    Accessible,
    AccessDenied,
    Missing,
    /// <summary>扫描后文件夹身份发生变化，不可安全修改。</summary>
    Unstable,
    /// <summary>重解析点 / 联接 / 符号链接，默认跳过。</summary>
    ReparsePoint,
}

/// <summary>
/// 桌面第一层文件夹的只读投影。此对象不持有任何可写句柄。
/// </summary>
public sealed record DesktopFolder(
    string Name,
    string FullPath,
    FolderIdentity? Identity,
    bool IsReparsePoint,
    FolderAccessState Access,
    IconResourceSpec? CurrentIcon,
    bool HasDesktopIni,
    DateTimeOffset? LastWriteUtc,
    string? Error);

public sealed record ScanIssue(string FullPath, string Code, string Message);

public sealed record ScanResult(
    string DesktopPath,
    IReadOnlyList<DesktopFolder> Folders,
    IReadOnlyList<ScanIssue> Issues,
    DateTimeOffset ScannedAtUtc);