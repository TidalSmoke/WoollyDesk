using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Infrastructure.Imaging;

public sealed record EdgeCleanupStats(int ClearedPixels, int FadedPixels);

/// <summary>
/// 保守的透明边缘清理：只从画布边界向内 flooding 低 alpha、接近白/黑的边缘，
/// 降低/清除与透明背景相连的疑似光圈或黑边；不会全局删除白色像素，也不会穿过不透明主体。
/// </summary>
public sealed class AlphaEdgeProcessor
{
    public EdgeCleanupStats Apply(ImagePixelBuffer image, EdgeCleanupOptions options)
    {
        if (!options.Enabled || options.Strength <= 0)
        {
            return new EdgeCleanupStats(0, 0);
        }

        var strength = Math.Clamp(options.Strength, 0, 1);
        var cutoff = Math.Max((byte)1, options.AlphaCutoff);
        var visited = new bool[image.Width * image.Height];
        var queue = new Queue<(int X, int Y)>();
        var spill = new List<(int X, int Y)>();

        for (var x = 0; x < image.Width; x++)
        {
            Enqueue(x, 0);
            Enqueue(x, image.Height - 1);
        }

        for (var y = 1; y < image.Height - 1; y++)
        {
            Enqueue(0, y);
            Enqueue(image.Width - 1, y);
        }

        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            var index = ((y * image.Width) + x) * 4;
            var alpha = image.Pixels[index + 3];

            if (alpha > 0)
            {
                spill.Add((x, y));
            }

            // 只沿透明或“白/黑且低 alpha”的边缘扩散，避免进入彩色主体或高 alpha 白色主体。
            if (alpha > 0 && (alpha > cutoff || !IsNeutral(image.Pixels[index], image.Pixels[index + 1], image.Pixels[index + 2], options)))
            {
                continue;
            }

            Enqueue(x - 1, y);
            Enqueue(x + 1, y);
            Enqueue(x, y - 1);
            Enqueue(x, y + 1);
        }

        var cleared = 0;
        var faded = 0;
        foreach (var (x, y) in spill)
        {
            var index = ((y * image.Width) + x) * 4;
            var alpha = image.Pixels[index + 3];
            if (alpha == 0)
            {
                continue;
            }

            var reduced = (int)Math.Round(alpha * (1 - strength));
            if (reduced <= 1 || alpha <= cutoff && strength >= 0.75)
            {
                image.Pixels[index] = 0;
                image.Pixels[index + 1] = 0;
                image.Pixels[index + 2] = 0;
                image.Pixels[index + 3] = 0;
                cleared++;
                continue;
            }

            image.Pixels[index + 3] = (byte)Math.Clamp(reduced, 1, 255);
            faded++;
        }

        return new EdgeCleanupStats(cleared, faded);

        void Enqueue(int x, int y)
        {
            if (x < 0 || y < 0 || x >= image.Width || y >= image.Height)
            {
                return;
            }

            var index = (y * image.Width) + x;
            if (visited[index])
            {
                return;
            }

            var alpha = image.Pixels[(index * 4) + 3];
            if (alpha == 0)
            {
                visited[index] = true;
                queue.Enqueue((x, y));
                return;
            }

            if (alpha > cutoff ||
                !IsNeutral(
                    image.Pixels[(index * 4)],
                    image.Pixels[(index * 4) + 1],
                    image.Pixels[(index * 4) + 2],
                    options))
            {
                return;
            }

            visited[index] = true;
            queue.Enqueue((x, y));
        }
    }

    private static bool IsNeutral(byte blue, byte green, byte red, EdgeCleanupOptions options) =>
        (red >= options.WhiteThreshold && green >= options.WhiteThreshold && blue >= options.WhiteThreshold) ||
        (red <= options.BlackThreshold && green <= options.BlackThreshold && blue <= options.BlackThreshold);
}