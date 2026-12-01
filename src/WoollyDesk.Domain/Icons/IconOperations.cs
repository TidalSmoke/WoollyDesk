using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Domain.Icons;

public sealed record IconApplyRequest(
    string FolderPath,
    FolderIdentity? ExpectedIdentity,
    string IconFilePath,
    int IconIndex = 0);

public sealed record IconResetRequest(
    string FolderPath,
    FolderIdentity? ExpectedIdentity);

public enum IconOperationStatus
{
    Succeeded,
    Failed,
    Skipped,
    /// <summary>批量失败后由调用方策略回滚。</summary>
    RolledBack,
    /// <summary>外部配置或身份已变化，安全终止且未写入。</summary>
    Conflict,
    /// <summary>目标不安全：重解析点、共享路径、越权目录等。</summary>
    UnsafeTarget,
    /// <summary>不在允许操作范围内。</summary>
    NotAllowed,
}

public sealed record IconOperationResult(
    IconOperationStatus Status,
    string FolderPath,
    Guid? TransactionId,
    string? SnapshotId,
    string? Message)
{
    public bool Succeeded => Status == IconOperationStatus.Succeeded;

    public static IconOperationResult Fail(IconOperationStatus status, string folderPath, string message, Guid? tx = null) =>
        new(status, folderPath, tx, null, message);
}

public sealed record BatchIconOptions(bool RollbackOnFailure = false);

public sealed record BatchIconResult(Guid TransactionId, IReadOnlyList<IconOperationResult> Items)
{
    public bool AllSucceeded => Items.All(i => i.Succeeded);
}