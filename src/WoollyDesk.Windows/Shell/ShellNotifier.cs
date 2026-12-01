using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Windows.Interop;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// 仅通知资源管理器刷新目标文件夹，不执行任何全局图标缓存清理。
/// </summary>
public sealed class ShellNotifier : IShellNotifier
{
    public void NotifyFolderChanged(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        try
        {
            NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEDIR, NativeMethods.SHCNF_PATHW, folderPath, IntPtr.Zero);
            NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEITEM, NativeMethods.SHCNF_PATHW, folderPath, IntPtr.Zero);
        }
        catch (Exception)
        {
            // Shell 通知失败不影响已完成的图标配置；下次资源管理器刷新仍会生效。
        }
    }
}