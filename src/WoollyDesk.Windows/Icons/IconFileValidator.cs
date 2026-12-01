using WoollyDesk.Domain.Safety;

namespace WoollyDesk.Windows.Icons;

/// <summary>ICO 文件的最小结构校验。完整多尺寸校验由主题资源层负责。</summary>
public static class IconFileValidator
{
    public const int MaxIconFileBytes = 16 * 1024 * 1024;

    public static bool TryValidate(string? path, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(path) || !PathSafety.IsLocalAbsolutePath(path))
        {
            error = "图标路径不是受支持的本地绝对路径。";
            return false;
        }

        if (!string.Equals(Path.GetExtension(path), ".ico", StringComparison.OrdinalIgnoreCase))
        {
            error = "图标文件必须为 .ico 格式。";
            return false;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                error = "图标文件不存在。";
                return false;
            }

            if (info.Length <= 0 || info.Length > MaxIconFileBytes)
            {
                error = "图标文件大小异常。";
                return false;
            }

            Span<byte> header = stackalloc byte[6];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Read(header) != header.Length)
            {
                error = "图标文件头不完整。";
                return false;
            }

            var reserved = BitConverter.ToUInt16(header[..2]);
            var type = BitConverter.ToUInt16(header[2..4]);
            var count = BitConverter.ToUInt16(header[4..6]);

            if (reserved != 0 || type != 1 || count is 0 or > 256)
            {
                error = "图标文件头无效。";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }
}