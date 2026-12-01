using WoollyDesk.Domain.Folders;

namespace WoollyDesk.Domain.Abstractions;

public interface IDesktopPathProvider
{
    /// <summary>通过 Windows Known Folder API 获取当前用户真实桌面路径（含 OneDrive 重定向）。</summary>
    string GetDesktopPath();
}

public interface IDesktopScanner
{
    Task<ScanResult> ScanAsync(CancellationToken cancellationToken = default);
}

public interface IOperationScope
{
    /// <summary>目标文件夹是否位于允许操作的根目录之下（默认仅当前用户桌面）。</summary>
    bool IsAllowed(string folderPath);
}