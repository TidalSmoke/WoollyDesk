using System.Buffers.Binary;

namespace WoollyDesk.Infrastructure.Themes;

public sealed record PngInfo(bool IsValid, int Width, int Height, int BitDepth, int ColorType, bool HasAlpha, string? Error)
{
    public static PngInfo Invalid(string error) => new(false, 0, 0, 0, 0, false, error);
}

/// <summary>PNG 结构、尺寸与透明通道校验。</summary>
public static class PngValidator
{
    public const int MaxPngBytes = 32 * 1024 * 1024;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static PngInfo Inspect(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return PngInfo.Invalid("图片不存在。");
            }

            if (info.Length < 33 || info.Length > MaxPngBytes)
            {
                return PngInfo.Invalid("图片大小异常。");
            }

            var bytes = File.ReadAllBytes(path);
            if (!bytes.AsSpan(0, 8).SequenceEqual(Signature))
            {
                return PngInfo.Invalid("不是有效的 PNG 文件。");
            }

            var offset = 8;
            var width = 0;
            var height = 0;
            var bitDepth = 0;
            var colorType = 0;
            var sawHeader = false;
            var hasAlpha = false;

            while (offset + 8 <= bytes.Length)
            {
                var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4)));
                if (length < 0 || offset + 12 + length > bytes.Length)
                {
                    break;
                }

                var type = System.Text.Encoding.ASCII.GetString(bytes, offset + 4, 4);
                var dataOffset = offset + 8;

                switch (type)
                {
                    case "IHDR":
                        if (length < 13)
                        {
                            return PngInfo.Invalid("PNG 头信息不完整。");
                        }

                        width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(dataOffset, 4)));
                        height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(dataOffset + 4, 4)));
                        bitDepth = bytes[dataOffset + 8];
                        colorType = bytes[dataOffset + 9];
                        sawHeader = true;
                        hasAlpha = colorType is 4 or 6;
                        break;

                    case "tRNS":
                        hasAlpha = true;
                        break;
                }

                offset += 12 + length;
            }

            if (!sawHeader || width <= 0 || height <= 0 || width > 8192 || height > 8192)
            {
                return PngInfo.Invalid("PNG 尺寸无效。");
            }

            return new PngInfo(true, width, height, bitDepth, colorType, hasAlpha, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
        {
            return PngInfo.Invalid(ex.Message);
        }
    }
}