using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>灰度蒙版读写与合成。蒙版 0=擦除，255=保留；源图只读。</summary>
internal static class CreatorMaskCodec
{
    public static void SaveOpaque(string destinationPng, int width, int height)
    {
        ValidateSize(width, height);
        var mask = new byte[checked(width * height)];
        Array.Fill(mask, byte.MaxValue);
        Save(mask, width, height, destinationPng);
    }

    public static void Save(byte[] mask, int width, int height, string destinationPng)
    {
        ValidateSize(width, height);
        if (mask.Length != checked(width * height))
        {
            throw new ArgumentException("蒙版长度与尺寸不一致。", nameof(mask));
        }

        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Gray8,
            null,
            mask,
            width);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPng))!);
        using var stream = new FileStream(destinationPng, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }

    public static byte[] Load(string maskPng, int width, int height)
    {
        ValidateSize(width, height);
        using var stream = new FileStream(maskPng, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("蒙版没有可解码的帧。");
        }

        var frame = decoder.Frames[0];
        if (frame.PixelWidth != width || frame.PixelHeight != height)
        {
            throw new InvalidDataException("蒙版尺寸与底图不一致。");
        }

        BitmapSource source = frame;
        if (frame.Format != PixelFormats.Gray8)
        {
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Gray8, null, 0);
            converted.Freeze();
            source = converted;
        }
        else
        {
            frame.Freeze();
        }

        var mask = new byte[checked(width * height)];
        source.CopyPixels(mask, width, 0);
        return mask;
    }

    public static void Apply(string basePng, string maskPng, string destinationPng)
    {
        var baseBuffer = ImageCodec.LoadBgra32(basePng);
        var mask = Load(maskPng, baseBuffer.Width, baseBuffer.Height);

        for (var pixel = 0; pixel < mask.Length; pixel++)
        {
            var alphaIndex = (pixel * 4) + 3;
            baseBuffer.Pixels[alphaIndex] = (byte)(
                (baseBuffer.Pixels[alphaIndex] * mask[pixel] + 127) / 255);
        }

        ImageCodec.SavePng(baseBuffer, destinationPng);
    }

    private static void ValidateSize(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > ImageCodec.MaxPixels)
        {
            throw new InvalidDataException("蒙版尺寸超出安全限制。");
        }
    }
}