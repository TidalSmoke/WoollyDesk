using System.Windows.Media;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Infrastructure.Themes;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>
/// 创作工坊图像端口实现。CPU 图像处理放到线程池，避免阻塞 WPF UI；
/// 只在应用私有草稿/导出目录写文件。
/// </summary>
public sealed class CreatorImageService : ICreatorImageService
{
    private readonly IconQualityAnalyzer _analyzer;
    private readonly ImageNormalizer _normalizer;
    private readonly MultiSizeIcoEncoder _icoEncoder;

    public CreatorImageService(
        IconQualityAnalyzer analyzer,
        ImageNormalizer normalizer,
        MultiSizeIcoEncoder icoEncoder)
    {
        _analyzer = analyzer;
        _normalizer = normalizer;
        _icoEncoder = icoEncoder;
    }

    public Task<IconQualityReport> AnalyzeAsync(
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateSource(sourcePath);
                return _analyzer.Analyze(sourcePath);
            },
            cancellationToken);

    public Task NormalizeAsync(
        string sourcePath,
        string destinationPng,
        ImageNormalizationOptions options,
        CancellationToken cancellationToken = default) =>
        NormalizeAsync(sourcePath, destinationPng, options, null, cancellationToken);

    public Task NormalizeAsync(
        string sourcePath,
        string destinationPng,
        ImageNormalizationOptions options,
        EdgeCleanupOptions? edgeCleanup,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateSource(sourcePath);
                _normalizer.Normalize(sourcePath, destinationPng, options, edgeCleanup);
            },
            cancellationToken);

    public Task<IcoEncodeResult> EncodeIcoAsync(
        string normalizedPng,
        string destinationIco,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var png = PngValidator.Inspect(normalizedPng);
                if (!png.IsValid)
                {
                    return new IcoEncodeResult(false, png.Error ?? "标准化 PNG 无效。", []);
                }

                return _icoEncoder.Encode(normalizedPng, destinationIco);
            },
            cancellationToken);

    public Task CreatePreviewAsync(
        IReadOnlyList<string> iconPaths,
        string destinationPng,
        bool dark,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                CreatePreviewCore(iconPaths, destinationPng, dark);
            },
            cancellationToken);

    public Task CreateOpaqueMaskAsync(
        string destinationPng,
        int width,
        int height,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                CreatorMaskCodec.SaveOpaque(destinationPng, width, height);
            },
            cancellationToken);

    public Task<byte[]> ReadMaskAsync(
        string maskPng,
        int width,
        int height,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return CreatorMaskCodec.Load(maskPng, width, height);
            },
            cancellationToken);

    public Task SaveMaskAsync(
        byte[] mask,
        int width,
        int height,
        string destinationPng,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                CreatorMaskCodec.Save(mask, width, height, destinationPng);
            },
            cancellationToken);

    public Task ApplyMaskAsync(
        string basePng,
        string maskPng,
        string destinationPng,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                CreatorMaskCodec.Apply(basePng, maskPng, destinationPng);
            },
            cancellationToken);

    private static void ValidateSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("素材文件不存在。", path);
        }

        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase))
        {
            var png = PngValidator.Inspect(path);
            if (!png.IsValid)
            {
                throw new InvalidDataException(png.Error ?? "PNG 校验失败。");
            }

            return;
        }

        if (string.Equals(extension, ".ico", StringComparison.OrdinalIgnoreCase))
        {
            var ico = IcoValidator.Inspect(path);
            if (!ico.IsValid)
            {
                throw new InvalidDataException(ico.Error ?? "ICO 校验失败。");
            }

            return;
        }

        throw new InvalidDataException("仅支持 PNG 或 ICO 素材。");
    }

    private static void CreatePreviewCore(
        IReadOnlyList<string> iconPaths,
        string destinationPng,
        bool dark)
    {
        const int width = 1280;
        const int height = 620;
        const int iconSize = 160;
        const int gap = 26;

        var canvas = new ImagePixelBuffer(width, height);
        canvas.Fill(dark ? Color.FromRgb(47, 53, 50) : Color.FromRgb(248, 246, 242));

        var icons = iconPaths
            .Where(static path => File.Exists(path))
            .Take(10)
            .ToList();

        if (icons.Count > 0)
        {
            var columns = Math.Min(5, icons.Count);
            var rows = (icons.Count + 4) / 5;
            var gridWidth = (columns * iconSize) + ((columns - 1) * gap);
            var gridHeight = (rows * iconSize) + ((rows - 1) * gap);
            var startX = (width - gridWidth) / 2;
            var startY = (height - gridHeight) / 2;

            for (var index = 0; index < icons.Count; index++)
            {
                var source = ImageCodec.LoadBgra32(icons[index]).Resize(iconSize, iconSize);
                var column = index % 5;
                var row = index / 5;
                canvas.Blend(source, startX + (column * (iconSize + gap)), startY + (row * (iconSize + gap)));
            }
        }

        ImageCodec.SavePng(canvas, destinationPng);
    }
}