using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Domain.Icons;

/// <summary>
/// 修改前的完整原始状态快照。任何写入真实桌面之前必须先持久化。
/// 原始 desktop.ini 字节保存在独立快照目录中，不依赖主数据库。
/// </summary>
public sealed class IconSnapshot
{
    public required string SnapshotId { get; init; }

    public required string FolderPath { get; init; }

    public FolderIdentity Identity { get; init; }

    public bool DesktopIniExisted { get; init; }

    /// <summary>原始 desktop.ini 字节，持久化时写入独立 .bin 文件，不进入 JSON。</summary>
    public byte[]? OriginalDesktopIniBytes { get; set; }

    public string? OriginalDesktopIniHash { get; init; }

    public FileAttributes DesktopIniAttributes { get; init; }

    public FileAttributes FolderAttributes { get; init; }

    public string? OriginalIconPath { get; init; }

    public int? OriginalIconIndex { get; init; }

    /// <summary>
    /// 本次操作“将要写入”的内容哈希（写入前即可计算）。
    /// 恢复时只有当前哈希等于该值，才允许认定文件未被外部修改。
    /// </summary>
    public string? PlannedDesktopIniHash { get; init; }

    /// <summary>本次操作的结果是否是不存在 desktop.ini（例如恢复为“原本没有配置”）。</summary>
    public bool PlannedRemoveDesktopIni { get; init; }

    public DateTimeOffset CapturedAtUtc { get; init; }
}