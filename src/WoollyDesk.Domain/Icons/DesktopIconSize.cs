namespace WoollyDesk.Domain.Icons;

/// <summary>
/// Windows 桌面图标大小是 Explorer 的全局视图设置，不支持按文件夹单独设置。
/// 本功能只调整桌面视图，不修改文件夹、desktop.ini 或任何用户文件。
/// </summary>
public sealed record DesktopIconSizeState(
    int CurrentSize,
    int? BackupSize,
    int? AppliedSize,
    bool CanRestore);

public enum DesktopIconSizeStatus
{
    Success,
    InvalidSize,
    Unsupported,
    Conflict,
    NoBackup,
    Failed,
}

public sealed record DesktopIconSizeResult(
    DesktopIconSizeStatus Status,
    int? CurrentSize,
    int? BackupSize,
    string Message)
{
    public bool Succeeded => Status == DesktopIconSizeStatus.Success;
}