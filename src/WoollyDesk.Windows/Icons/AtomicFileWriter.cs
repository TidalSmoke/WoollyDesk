using System.ComponentModel;
using System.Runtime.InteropServices;
using WoollyDesk.Windows.Interop;

namespace WoollyDesk.Windows.Icons;

/// <summary>
/// 同目录临时文件 + MoveFileEx 原子替换。写入过程中断电或异常退出
/// 不会产生被截断的 desktop.ini。
/// </summary>
public static class AtomicFileWriter
{
    public static void WriteAllBytes(string targetPath, byte[] content, FileAttributes desiredAttributes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new ArgumentException("目标路径缺少父目录。", nameof(targetPath));

        var tempPath = Path.Combine(directory, $".woollydesk-{Guid.NewGuid():N}.tmp");
        FileAttributes? originalTargetAttributes = null;

        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.SetAttributes(tempPath, desiredAttributes);

            if (File.Exists(targetPath))
            {
                var existing = File.GetAttributes(targetPath);
                originalTargetAttributes = existing;
                if ((existing & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(targetPath, existing & ~FileAttributes.ReadOnly);
                }
            }

            if (!NativeMethods.MoveFileExW(
                    tempPath,
                    targetPath,
                    NativeMethods.MOVEFILE_REPLACE_EXISTING | NativeMethods.MOVEFILE_WRITE_THROUGH))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "原子替换 desktop.ini 失败。");
            }

            originalTargetAttributes = null;

            // MoveFileEx 可能把目标原有的 Archive 等属性带入结果，显式收敛到期望属性。
            File.SetAttributes(targetPath, desiredAttributes);
        }
        finally
        {
            if (originalTargetAttributes is { } attributes && File.Exists(targetPath))
            {
                try
                {
                    File.SetAttributes(targetPath, attributes);
                }
                catch (Exception)
                {
                    // 恢复目标属性失败不影响数据完整性。
                }
            }

            try
            {
                if (File.Exists(tempPath))
                {
                    File.SetAttributes(tempPath, FileAttributes.Normal);
                    File.Delete(tempPath);
                }
            }
            catch (Exception)
            {
                // 清理失败只会留下 .woollydesk-*.tmp，不影响用户原始文件。
            }
        }
    }
}