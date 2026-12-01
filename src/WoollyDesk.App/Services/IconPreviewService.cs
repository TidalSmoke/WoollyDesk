using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WoollyDesk.App.Services;

/// <summary>
/// 只读加载 ICO / PNG 预览。ICO 会选择最接近目标显示尺寸的图层，
/// 结果冻结后缓存，供列表、主题卡与预览画布复用。
/// </summary>
public sealed class IconPreviewService
{
    private readonly Dictionary<(string Path, int Size), ImageSource?> _cache = [];
    private readonly object _gate = new();

    public ImageSource? Load(string? path, int size)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var key = (path, size);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        var image = TryLoadIcon(path, size);

        lock (_gate)
        {
            _cache[key] = image;
        }

        return image;
    }

    public ImageSource? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ImageSource? TryLoadIcon(string path, int size)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);

            BitmapFrame frame;
            if (decoder is IconBitmapDecoder iconDecoder && iconDecoder.Frames.Count > 0)
            {
                frame = iconDecoder.Frames
                    .OrderBy(f => f.PixelWidth >= size ? 0 : 1)
                    .ThenBy(f => Math.Abs(f.PixelWidth - size))
                    .First();
            }
            else
            {
                frame = decoder.Frames[0];
            }

            frame.Freeze();
            return frame;
        }
        catch (Exception)
        {
            return null;
        }
    }
}