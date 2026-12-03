using System.Windows.Media;
using System.Windows.Media.Imaging;
using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>
/// 直通 alpha 的 BGRA 像素缓冲。所有缩放使用预乘 alpha 采样，
/// 避免在透明边缘引入新的白边/黑边。
/// </summary>
public sealed class ImagePixelBuffer
{
    public ImagePixelBuffer(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "图像尺寸必须为正。");
        }

        Width = width;
        Height = height;
        Pixels = new byte[checked(width * height * 4)];
    }

    public ImagePixelBuffer(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "图像尺寸必须为正。");
        }

        if (pixels.Length != checked(width * height * 4))
        {
            throw new ArgumentException("像素缓冲区长度与尺寸不一致。", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public int Stride => Width * 4;

    public void Fill(Color color)
    {
        for (var i = 0; i < Pixels.Length; i += 4)
        {
            Pixels[i] = color.B;
            Pixels[i + 1] = color.G;
            Pixels[i + 2] = color.R;
            Pixels[i + 3] = color.A;
        }
    }

    public PixelBounds? FindAlphaBounds(byte threshold)
{
    var left = Width;
    var top = Height;
    var right = -1;
    var bottom = -1;

    for (var y = 0; y < Height; y++)
    {
        for (var x = 0; x < Width; x++)
        {
            if (Pixels[((y * Width) + x) * 4 + 3] < threshold)
            {
                continue;
            }

            if (x < left)
            {
                left = x;
            }

            if (x > right)
            {
                right = x;
            }

            if (y < top)
            {
                top = y;
            }

            if (y > bottom)
            {
                bottom = y;
            }
        }
    }

    return right < left || bottom < top ? null : new PixelBounds(left, top, right, bottom);
}

public ImagePixelBuffer Crop(PixelBounds bounds)
    {
        var left = Math.Clamp(bounds.Left, 0, Width - 1);
        var top = Math.Clamp(bounds.Top, 0, Height - 1);
        var right = Math.Clamp(bounds.Right, left, Width - 1);
        var bottom = Math.Clamp(bounds.Bottom, top, Height - 1);
        var width = right - left + 1;
        var height = bottom - top + 1;
        var result = new ImagePixelBuffer(width, height);

        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(
                Pixels,
                ((top + y) * Width + left) * 4,
                result.Pixels,
                y * result.Stride,
                width * 4);
        }

        return result;
    }

    public ImagePixelBuffer Resize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "目标尺寸必须为正。");
        }

        var result = new ImagePixelBuffer(width, height);
        var scaleX = Width / (double)width;
        var scaleY = Height / (double)height;

        if (scaleX < 1.0 && scaleY < 1.0)
        {
            ResizeBilinear(result);
        }
        else
        {
            ResizeArea(result, scaleX, scaleY);
        }

        return result;
    }

    public void Blend(ImagePixelBuffer source, int left, int top)
    {
        for (var y = 0; y < source.Height; y++)
        {
            var dy = top + y;
            if (dy < 0 || dy >= Height)
            {
                continue;
            }

            for (var x = 0; x < source.Width; x++)
            {
                var dx = left + x;
                if (dx < 0 || dx >= Width)
                {
                    continue;
                }

                var si = (y * source.Width + x) * 4;
                var di = (dy * Width + dx) * 4;
                var sa = source.Pixels[si + 3];
                if (sa == 0)
                {
                    continue;
                }

                if (sa == 255)
                {
                    Pixels[di] = source.Pixels[si];
                    Pixels[di + 1] = source.Pixels[si + 1];
                    Pixels[di + 2] = source.Pixels[si + 2];
                    Pixels[di + 3] = 255;
                    continue;
                }

                var da = Pixels[di + 3];
                var outA = sa + (da * (255 - sa) / 255);
                if (outA == 0)
                {
                    continue;
                }

                // 预乘 alpha 的 source-over 合成。
                var srcWeight = sa;
                var dstWeight = da * (255 - sa) / 255;
                Pixels[di] = (byte)((source.Pixels[si] * srcWeight + Pixels[di] * dstWeight) / outA);
                Pixels[di + 1] = (byte)((source.Pixels[si + 1] * srcWeight + Pixels[di + 1] * dstWeight) / outA);
                Pixels[di + 2] = (byte)((source.Pixels[si + 2] * srcWeight + Pixels[di + 2] * dstWeight) / outA);
                Pixels[di + 3] = (byte)outA;
            }
        }
    }

    private void ResizeBilinear(ImagePixelBuffer destination)
    {
        var scaleX = Width / (double)destination.Width;
        var scaleY = Height / (double)destination.Height;

        for (var y = 0; y < destination.Height; y++)
        {
            var sourceY = ((y + 0.5) * scaleY) - 0.5;
            var y0 = (int)Math.Floor(sourceY);
            var wy = sourceY - y0;
            y0 = Math.Clamp(y0, 0, Height - 1);
            var y1 = Math.Clamp(y0 + 1, 0, Height - 1);

            for (var x = 0; x < destination.Width; x++)
            {
                var sourceX = ((x + 0.5) * scaleX) - 0.5;
                var x0 = (int)Math.Floor(sourceX);
                var wx = sourceX - x0;
                x0 = Math.Clamp(x0, 0, Width - 1);
                var x1 = Math.Clamp(x0 + 1, 0, Width - 1);

                var a = 0.0;
                var r = 0.0;
                var g = 0.0;
                var b = 0.0;

                Sample(x0, y0, (1 - wx) * (1 - wy), ref a, ref r, ref g, ref b);
                Sample(x1, y0, wx * (1 - wy), ref a, ref r, ref g, ref b);
                Sample(x0, y1, (1 - wx) * wy, ref a, ref r, ref g, ref b);
                Sample(x1, y1, wx * wy, ref a, ref r, ref g, ref b);

                Write(destination, x, y, a, r, g, b);
            }
        }
    }

    private void ResizeArea(ImagePixelBuffer destination, double scaleX, double scaleY)
    {
        for (var y = 0; y < destination.Height; y++)
        {
            var sy0 = y * scaleY;
            var sy1 = (y + 1) * scaleY;
            var iy0 = Math.Clamp((int)Math.Floor(sy0), 0, Height - 1);
            var iy1 = Math.Clamp((int)Math.Ceiling(sy1) - 1, iy0, Height - 1);

            for (var x = 0; x < destination.Width; x++)
            {
                var sx0 = x * scaleX;
                var sx1 = (x + 1) * scaleX;
                var ix0 = Math.Clamp((int)Math.Floor(sx0), 0, Width - 1);
                var ix1 = Math.Clamp((int)Math.Ceiling(sx1) - 1, ix0, Width - 1);

                var alphaWeight = 0.0;
                var weight = 0.0;
                var premulR = 0.0;
                var premulG = 0.0;
                var premulB = 0.0;

                for (var sy = iy0; sy <= iy1; sy++)
                {
                    var wy = Math.Min(sy1, sy + 1) - Math.Max(sy0, sy);
                    if (wy <= 0)
                    {
                        continue;
                    }

                    for (var sx = ix0; sx <= ix1; sx++)
                    {
                        var wx = Math.Min(sx1, sx + 1) - Math.Max(sx0, sx);
                        if (wx <= 0)
                        {
                            continue;
                        }

                        var w = wx * wy;
                        var index = ((sy * Width) + sx) * 4;
                        var a = Pixels[index + 3];
                        var normalizedAlpha = a / 255.0;

                        weight += w;
                        alphaWeight += a * w;
                        premulR += Pixels[index + 2] * normalizedAlpha * w;
                        premulG += Pixels[index + 1] * normalizedAlpha * w;
                        premulB += Pixels[index] * normalizedAlpha * w;
                    }
                }

                if (weight <= 0 || alphaWeight <= 0)
                {
                    destination.Pixels[((y * destination.Width) + x) * 4 + 3] = 0;
                    continue;
                }

                var outputAlpha = alphaWeight / weight;
                var colorScale = 255.0 / alphaWeight;
                Write(
                    destination,
                    x,
                    y,
                    outputAlpha,
                    premulR * colorScale,
                    premulG * colorScale,
                    premulB * colorScale);
            }
        }
    }

    private void Sample(int x, int y, double weight, ref double alpha, ref double red, ref double green, ref double blue)
    {
        if (weight <= 0)
        {
            return;
        }

        var index = ((y * Width) + x) * 4;
        var a = Pixels[index + 3];
        var normalizedAlpha = a / 255.0;
        alpha += a * weight;
        red += Pixels[index + 2] * normalizedAlpha * weight;
        green += Pixels[index + 1] * normalizedAlpha * weight;
        blue += Pixels[index] * normalizedAlpha * weight;
    }

    private static void Write(
        ImagePixelBuffer destination,
        int x,
        int y,
        double alpha,
        double premulRed,
        double premulGreen,
        double premulBlue)
    {
        var index = ((y * destination.Width) + x) * 4;
        var outputAlpha = Math.Clamp((int)Math.Round(alpha), 0, 255);
        destination.Pixels[index + 3] = (byte)outputAlpha;

        if (outputAlpha == 0)
        {
            destination.Pixels[index] = 0;
            destination.Pixels[index + 1] = 0;
            destination.Pixels[index + 2] = 0;
            return;
        }

        var alphaWeight = alpha;
        if (alphaWeight <= 0)
        {
            destination.Pixels[index] = 0;
            destination.Pixels[index + 1] = 0;
            destination.Pixels[index + 2] = 0;
            return;
        }

        // alpha is a 0..255 sum. Divide premultiplied color by the alpha sum.
        destination.Pixels[index] = (byte)Math.Clamp((int)Math.Round(premulBlue * 255.0 / alphaWeight), 0, 255);
        destination.Pixels[index + 1] = (byte)Math.Clamp((int)Math.Round(premulGreen * 255.0 / alphaWeight), 0, 255);
        destination.Pixels[index + 2] = (byte)Math.Clamp((int)Math.Round(premulRed * 255.0 / alphaWeight), 0, 255);
    }
}