using System.Globalization;

namespace WoollyDesk.Domain.Folders;

/// <summary>
/// 文件夹稳定身份：NTFS 卷序列号 + 文件索引。
/// 用于识别“扫描时的文件夹”与“真正要修改的文件夹”是否为同一对象，
/// 防止扫描后路径被替换导致误操作。
/// </summary>
public readonly record struct FolderIdentity(uint VolumeSerialNumber, uint FileIndexHigh, uint FileIndexLow)
{
    public bool IsEmpty => VolumeSerialNumber == 0 && FileIndexHigh == 0 && FileIndexLow == 0;

    public static FolderIdentity FromFileIndex(uint volumeSerialNumber, ulong fileIndex) =>
        new(volumeSerialNumber, (uint)(fileIndex >> 32), (uint)(fileIndex & 0xFFFF_FFFF));

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{VolumeSerialNumber:x8}:{FileIndexHigh:x8}{FileIndexLow:x8}");

    public static bool TryParse(string? text, out FolderIdentity identity)
    {
        identity = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split(':', 2);
        if (parts.Length != 2)
        {
            return false;
        }

        if (!uint.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var volume))
        {
            return false;
        }

        var index = parts[1];
        if (index.Length != 16)
        {
            return false;
        }

        if (!uint.TryParse(index.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var high) ||
            !uint.TryParse(index.AsSpan(8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var low))
        {
            return false;
        }

        identity = new FolderIdentity(volume, high, low);
        return true;
    }
}