using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Windows.Interop;

namespace WoollyDesk.Windows.Support;

public sealed record FolderProbe(
    bool Exists,
    bool IsDirectory,
    bool IsReparsePoint,
    FolderIdentity? Identity,
    FileAttributes Attributes,
    bool AccessDenied,
    string? Error);

/// <summary>
/// 只读探测文件夹属性与稳定身份（卷序列号 + 文件索引）。
/// </summary>
public static class WindowsFolderInspector
{
    public static FolderProbe Probe(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            var isDirectory = (attributes & FileAttributes.Directory) != 0;
            var isReparsePoint = (attributes & FileAttributes.ReparsePoint) != 0;
            var identity = TryGetIdentity(path);

            return new FolderProbe(
                Exists: true,
                IsDirectory: isDirectory,
                IsReparsePoint: isReparsePoint,
                Identity: identity,
                Attributes: attributes,
                AccessDenied: false,
                Error: identity is null ? "无法读取文件夹身份标识。" : null);
        }
        catch (FileNotFoundException)
        {
            return new FolderProbe(false, false, false, null, default, false, "文件夹不存在。");
        }
        catch (DirectoryNotFoundException)
        {
            return new FolderProbe(false, false, false, null, default, false, "文件夹不存在。");
        }
        catch (UnauthorizedAccessException)
        {
            return new FolderProbe(true, true, false, null, default, true, "没有访问该文件夹的权限。");
        }
        catch (IOException ex)
        {
            return new FolderProbe(false, false, false, null, default, false, ex.Message);
        }
    }

    public static FolderIdentity? TryGetIdentity(string path)
    {
        try
        {
            using var handle = NativeMethods.CreateFileW(
                path,
                NativeMethods.FILE_READ_ATTRIBUTES,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                NativeMethods.FILE_FLAG_BACKUP_SEMANTICS | NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                return null;
            }

            if (!NativeMethods.GetFileInformationByHandle(handle, out var info))
            {
                return null;
            }

            var fileIndex = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
            return FolderIdentity.FromFileIndex(info.VolumeSerialNumber, fileIndex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
    }

    public static void SetAttributesOrThrow(string path, FileAttributes attributes)
    {
        File.SetAttributes(path, attributes);
    }
}