using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>
/// 将素材标准化为透明画布：按主体边界居中、保持比例、默认 8% 留白。
/// 缩放使用预乘 alpha，避免新增白边/黑边；不会修改原始素材。
/// </summary>
public sealed class ImageNormalizer
{
    public void Normalize(
        string sourcePath,
        string destinationPng,
        ImageNormalizationOptions options,
        EdgeCleanupOptions? edgeCleanup = null)
    {
        var canvasSize = Math.Clamp(options.CanvasSize, 256, 2048);
        var padding = Math.Clamp(options.PaddingRatio, 0, 0.45);
        var scale = Math.Clamp(options.Scale, 0.1, 3.0);
        var offsetX = Math.Clamp(options.OffsetX, -1, 1);
        var offsetY = Math.Clamp(options.OffsetY, -1, 1);

        var source = ImageCodec.LoadBgra32(sourcePath);
        var bounds = source.FindAlphaBounds(Math.Max((byte)1, options.AlphaThreshold));
        if (bounds is null)
        {
            throw new InvalidDataException("图片完全透明，无法生成图标。");
        }

        var subject = source.Crop(bounds);
        var content = canvasSize * (1 - (padding * 2));
        var factor = Math.Min(content / subject.Width, content / subject.Height) * scale;
        var targetWidth = Math.Max(1, (int)Math.Round(subject.Width * factor));
        var targetHeight = Math.Max(1, (int)Math.Round(subject.Height * factor));
        var target = subject.Resize(targetWidth, targetHeight);
        CleanNearTransparent(target, options.AlphaThreshold);

        var left = (canvasSize - targetWidth) / 2 + (int)Math.Round(offsetX * canvasSize / 2);
        var top = (canvasSize - targetHeight) / 2 + (int)Math.Round(offsetY * canvasSize / 2);

        var canvas = new ImagePixelBuffer(canvasSize, canvasSize);
        canvas.Blend(target, left, top);

        if (edgeCleanup is { Enabled: true, Strength: > 0 })
        {
            new AlphaEdgeProcessor().Apply(canvas, edgeCleanup);
        }

        ImageCodec.SavePng(canvas, destinationPng);
    }

    private static void CleanNearTransparent(ImagePixelBuffer image, byte threshold)
    {
        var cutoff = Math.Max((byte)1, threshold);
        for (var i = 0; i < image.Pixels.Length; i += 4)
        {
            if (image.Pixels[i + 3] >= cutoff)
            {
                continue;
            }

            image.Pixels[i] = 0;
            image.Pixels[i + 1] = 0;
            image.Pixels[i + 2] = 0;
            image.Pixels[i + 3] = 0;
        }
    }
}