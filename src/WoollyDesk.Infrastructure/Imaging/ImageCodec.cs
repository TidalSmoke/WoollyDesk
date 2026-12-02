using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>WPF 图像解码/编码辅助。所有方法不修改源文件，返回的位图均已冻结。</summary>
internal static class ImageCodec
{
    public const int MaxPixels = 32_000_000;

    public static ImagePixelBuffer LoadBgra32(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("图片没有可解码的帧。");
        }

        var frame = decoder.Frames
            .OrderByDescending(static f => (long)f.PixelWidth * f.PixelHeight)
            .First();

        if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 ||
            (long)frame.PixelWidth * frame.PixelHeight > MaxPixels)
        {
            throw new InvalidDataException("图片像素数量超出安全限制。");
        }

        BitmapSource source = frame;
        if (frame.Format != PixelFormats.Bgra32)
        {
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            source = converted;
        }
        else
        {
            source.Freeze();
        }

        var stride = source.PixelWidth * 4;
        var pixels = new byte[checked(stride * source.PixelHeight)];
        source.CopyPixels(pixels, stride, 0);
        return new ImagePixelBuffer(source.PixelWidth, source.PixelHeight, pixels);
    }

    public static void SavePng(ImagePixelBuffer buffer, string path)
    {
        var bitmap = BitmapSource.Create(
            buffer.Width,
            buffer.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            buffer.Pixels,
            buffer.Stride);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }

    public static byte[] EncodePng(ImagePixelBuffer buffer)
    {
        var bitmap = BitmapSource.Create(
            buffer.Width,
            buffer.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            buffer.Pixels,
            buffer.Stride);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}