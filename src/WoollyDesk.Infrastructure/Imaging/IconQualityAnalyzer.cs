using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>
/// 实际像素分析：透明比例、主体边界、留白、贴边、疑似白边/黑边与孤立杂点。
/// 不可靠的判断只输出“疑似”，不声称自动检测准确率。
/// </summary>
public sealed class IconQualityAnalyzer
{
    private const byte SubjectAlphaThreshold = 8;

    public IconQualityReport Analyze(string path)
    {
        var image = ImageCodec.LoadBgra32(path);
        return Analyze(image);
    }

    public IconQualityReport Analyze(ImagePixelBuffer image)
    {
        var total = image.Width * image.Height;
        var transparent = 0;
        var opaque = 0;
        var semi = 0;

        for (var i = 3; i < image.Pixels.Length; i += 4)
        {
            var alpha = image.Pixels[i];
            if (alpha == 0)
            {
                transparent++;
            }
            else if (alpha == 255)
            {
                opaque++;
            }
            else
            {
                semi++;
            }
        }

        var bounds = image.FindAlphaBounds(SubjectAlphaThreshold);
        var issues = new List<IconQualityIssue>();

        if (transparent == total)
        {
            issues.Add(new IconQualityIssue(
                "transparent-all",
                IconQualitySeverity.Error,
                "图片完全透明，无法作为图标素材。"));
        }

        var hasAlpha = transparent + semi > 0;
        if (!hasAlpha)
        {
            issues.Add(new IconQualityIssue(
                "opaque-background",
                IconQualitySeverity.Warning,
                "图片没有透明通道；如原图使用棋盘格或纯色背景，需要先去除背景。"));
        }

        if (bounds is null && transparent != total)
        {
            issues.Add(new IconQualityIssue(
                "no-subject",
                IconQualitySeverity.Warning,
                "未识别到清晰主体边界，可能只有极低透明度像素。"));
        }

        var minSize = Math.Min(image.Width, image.Height);
        if (minSize < 256)
        {
            issues.Add(new IconQualityIssue(
                "low-resolution",
                minSize < 128 ? IconQualitySeverity.Warning : IconQualitySeverity.Suggestion,
                $"源图较短边为 {minSize}px；生成 256px 图标时可能缺少细节。"));
        }

        var offsetX = 0.0;
        var offsetY = 0.0;
        var marginRatio = 0.0;

        if (bounds is not null)
        {
            var subjectCenterX = (bounds.Left + bounds.Right) / 2.0;
            var subjectCenterY = (bounds.Top + bounds.Bottom) / 2.0;
            offsetX = Math.Abs(subjectCenterX - ((image.Width - 1) / 2.0)) / image.Width;
            offsetY = Math.Abs(subjectCenterY - ((image.Height - 1) / 2.0)) / image.Height;

            if (offsetX > 0.18 || offsetY > 0.18)
            {
                issues.Add(new IconQualityIssue(
                    "subject-offset",
                    IconQualitySeverity.Suggestion,
                    "主体偏离画布中心；标准化时会自动居中，也可手动调整位置。"));
            }

            var margin = Math.Min(
                Math.Min(bounds.Left, image.Width - 1 - bounds.Right),
                Math.Min(bounds.Top, image.Height - 1 - bounds.Bottom));
            marginRatio = margin / (double)Math.Max(1, minSize);

            if (bounds.Left == 0 || bounds.Top == 0 ||
                bounds.Right == image.Width - 1 || bounds.Bottom == image.Height - 1)
            {
                issues.Add(new IconQualityIssue(
                    "subject-touches-edge",
                    IconQualitySeverity.Warning,
                    "主体触及图片边缘，标准化时可能无法保留完整轮廓。"));
            }
            else if (marginRatio < 0.02)
            {
                issues.Add(new IconQualityIssue(
                    "tight-margin",
                    IconQualitySeverity.Suggestion,
                    "主体离画布边缘很近；建议增加留白或检查是否被裁切。"));
            }
        }

        if (semi > total * 0.65)
        {
            issues.Add(new IconQualityIssue(
                "semi-transparent",
                IconQualitySeverity.Suggestion,
                "半透明像素占比较高，可能包含柔和毛发或未清理干净的背景。"));
        }

        var (whiteEdge, blackEdge, isolated) = ScanEdges(image);
        if (whiteEdge > Math.Max(8, opaque / 400))
        {
            issues.Add(new IconQualityIssue(
                "suspected-white-fringe",
                IconQualitySeverity.Suggestion,
                "疑似存在白色边缘/光圈；可用保守的边缘处理减少杂色。"));
        }

        if (blackEdge > Math.Max(8, opaque / 500))
        {
            issues.Add(new IconQualityIssue(
                "suspected-black-fringe",
                IconQualitySeverity.Suggestion,
                "疑似存在黑色边缘或颜色污染。"));
        }

        if (isolated > Math.Max(12, total / 2000))
        {
            issues.Add(new IconQualityIssue(
                "isolated-alpha",
                IconQualitySeverity.Suggestion,
                "检测到少量孤立 alpha 像素，可能是杂点或残留背景。"));
        }

        return new IconQualityReport(
            image.Width,
            image.Height,
            hasAlpha,
            transparent / (double)total,
            opaque / (double)total,
            semi / (double)total,
            minSize < 256,
            bounds,
            offsetX,
            offsetY,
            marginRatio,
            issues);
    }

    private static (int White, int Black, int Isolated) ScanEdges(ImagePixelBuffer image)
    {
        var white = 0;
        var black = 0;
        var isolated = 0;

        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var index = ((y * image.Width) + x) * 4;
                var alpha = image.Pixels[index + 3];
                if (alpha == 0)
                {
                    continue;
                }

                var hasNeighborAlpha = false;
                var touchesTransparent = false;

                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0)
                        {
                            continue;
                        }

                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= image.Width || ny >= image.Height)
                        {
                            continue;
                        }

                        var neighborAlpha = image.Pixels[((ny * image.Width) + nx) * 4 + 3];
                        if (neighborAlpha > 0)
                        {
                            hasNeighborAlpha = true;
                        }
                        else
                        {
                            touchesTransparent = true;
                        }
                    }
                }

                if (!hasNeighborAlpha)
                {
                    isolated++;
                }

                if (!touchesTransparent || alpha >= 200)
                {
                    continue;
                }

                var blue = image.Pixels[index];
                var green = image.Pixels[index + 1];
                var red = image.Pixels[index + 2];
                if (red > 235 && green > 235 && blue > 235)
                {
                    white++;
                }
                else if (red < 20 && green < 20 && blue < 20)
                {
                    black++;
                }
            }
        }

        return (white, black, isolated);
    }
}