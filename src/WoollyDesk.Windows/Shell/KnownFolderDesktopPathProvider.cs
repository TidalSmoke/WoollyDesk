using System.Runtime.InteropServices;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Windows.Interop;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// 使用 SHGetKnownFolderPath(FOLDERID_Desktop) 获取真实桌面路径，
/// 自动兼容 OneDrive 重定向、中文及非 ASCII 路径。
/// </summary>
public sealed class KnownFolderDesktopPathProvider : IDesktopPathProvider
{
    private static readonly Guid FolderIdDesktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");

    public string GetDesktopPath()
    {
        var hr = NativeMethods.SHGetKnownFolderPath(FolderIdDesktop, 0, IntPtr.Zero, out var pointer);
        if (hr != 0 || pointer == IntPtr.Zero)
        {
            throw new InvalidOperationException($"无法获取桌面路径（HRESULT 0x{hr:X8}）。");
        }

        try
        {
            var path = Marshal.PtrToStringUni(pointer);
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidOperationException("系统返回了空桌面路径。");
            }

            var full = Path.GetFullPath(path);
            if (!PathSafety.IsLocalAbsolutePath(full))
            {
                throw new InvalidOperationException("桌面路径不是受支持的本地绝对路径，已拒绝操作。");
            }

            if (!Directory.Exists(full))
            {
                throw new DirectoryNotFoundException($"桌面目录不存在：{full}");
            }

            return full;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }
}