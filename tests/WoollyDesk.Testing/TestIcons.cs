namespace WoollyDesk.Testing;

/// <summary>生成结构合法的测试 PNG / 多尺寸 ICO。</summary>
public static class TestIcons
{
    public const string Png1x1RgbaBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==";

    public static byte[] Png1x1Rgba { get; } = Convert.FromBase64String(Png1x1RgbaBase64);

    public static void WritePng(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Png1x1Rgba);
    }

    public static void WriteIco(string path, params int[] sizes)
    {
        if (sizes.Length == 0)
        {
            sizes = [16, 32, 48, 256];
        }

        var png = Png1x1Rgba;
        var header = new byte[6 + (sizes.Length * 16)];
        WriteUInt16(header, 0, 0);
        WriteUInt16(header, 2, 1);
        WriteUInt16(header, 4, (ushort)sizes.Length);

        var offset = header.Length;
        var images = new List<byte>(png.Length * sizes.Length);

        for (var i = 0; i < sizes.Length; i++)
        {
            var size = sizes[i];
            var entry = 6 + (i * 16);

            header[entry] = (byte)(size >= 256 ? 0 : size);
            header[entry + 1] = (byte)(size >= 256 ? 0 : size);
            header[entry + 2] = 0;
            header[entry + 3] = 0;
            WriteUInt16(header, entry + 4, 1);
            WriteUInt16(header, entry + 6, 32);
            WriteUInt32(header, entry + 8, (uint)png.Length);
            WriteUInt32(header, entry + 12, (uint)(offset + images.Count));

            images.AddRange(png);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [.. header, .. images]);
    }

    public static void WriteCorruptIco(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x00, 0x00, 0x09, 0x09, 0x09, 0x09, 0x00]);
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)(value >> 8);
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}