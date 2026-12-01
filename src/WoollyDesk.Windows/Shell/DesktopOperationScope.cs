using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Safety;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// 操作范围限制：默认只允许当前用户桌面下的第一层文件夹。
/// 测试与开发工具可以显式构造隔离根目录。
/// </summary>
public sealed class DesktopOperationScope : IOperationScope
{
    private readonly string _root;

    public DesktopOperationScope(IDesktopPathProvider desktopPathProvider)
        : this(desktopPathProvider.GetDesktopPath())
    {
    }

    public DesktopOperationScope(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    public string Root => _root;

    public bool IsAllowed(string folderPath)
    {
        if (!PathSafety.IsLocalAbsolutePath(folderPath))
        {
            return false;
        }

        return PathSafety.IsPathWithin(folderPath, _root) &&
               IsDirectChild(folderPath, _root);
    }

    private static bool IsDirectChild(string candidate, string root)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate)));
        return parent is not null &&
               string.Equals(Path.TrimEndingDirectorySeparator(parent), root, StringComparison.OrdinalIgnoreCase);
    }
}