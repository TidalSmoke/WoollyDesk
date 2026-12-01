namespace WoollyDesk.Infrastructure.Themes;

public sealed record IcoInfo(bool IsValid, IReadOnlyList<int> Sizes, string? Error)
{
    public static IcoInfo Invalid(string error) => new(false, [], error);
}

/// <summary>ICO 容器与内部图像尺寸校验（PNG 压缩与 DIB 两种内部格式）。</summary>
public static class IcoValidator
{
    public const int MaxIconFileBytes = 16 * 1024 * 1024;

    private static readonly uint[] AllowedDibSizes = [40, 52, 56, 64, 108, 124];

    public static IcoInfo Inspect(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return IcoInfo.Invalid("图标文件不存在。");
            }

            if (info.Length < 6 || info.Length > MaxIconFileBytes)
            {
                return IcoInfo.Invalid("图标文件大小异常。");
            }

            var bytes = File.ReadAllBytes(path);
            var reserved = ReadUInt16(bytes, 0);
            var type = ReadUInt16(bytes, 2);
            var count = ReadUInt16(bytes, 4);

            if (reserved != 0 || type != 1 || count is 0 or > 256)
            {
                return IcoInfo.Invalid("ICO 文件头无效。");
            }

            if (bytes.Length < 6 + (count * 16))
            {
                return IcoInfo.Invalid("ICO 目录不完整。");
            }

            var sizes = new List<int>(count);
            for (var i = 0; i < count; i++)
            {
                var offset = 6 + (i * 16);
                var width = bytes[offset];
                var height = bytes[offset + 1];
                var bitsPerPixel = ReadUInt16(bytes, offset + 6);
                var bytesInResource = ReadUInt32(bytes, offset + 8);
                var imageOffset = ReadUInt32(bytes, offset + 12);

                if (bytesInResource == 0 || imageOffset + bytesInResource > bytes.Length)
                {
                    return IcoInfo.Invalid($"第 {i + 1} 个图标图层越界。");
                }

                var size = width == 0 ? 256 : width;
                sizes.Add(size);

                var available = (int)Math.Min(bytesInResource, int.MaxValue);
                var slice = bytes.AsSpan((int)imageOffset, available);

                var isPng = slice.Length >= 8 &&
                            slice[0] == 0x89 && slice[1] == 0x50 && slice[2] == 0x4E && slice[3] == 0x47;
                var isDib = slice.Length >= 4 && AllowedDibSizes.Contains(ReadUInt32(slice, 0));

                if (!isPng && !isDib)
                {
                    return IcoInfo.Invalid($"第 {i + 1} 个图标图层格式无法识别（{height}px 高，{bitsPerPixel}bpp）。");
                }
            }

            if (sizes.Distinct().Count() != sizes.Count)
            {
                return IcoInfo.Invalid("ICO 包含重复尺寸图层。");
            }

            return new IcoInfo(true, sizes.OrderBy(static s => s).ToList(), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return IcoInfo.Invalid(ex.Message);
        }
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset) =>
        (ushort)(bytes[offset] | (bytes[offset + 1] << 8));

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset) =>
        (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
}