using WoollyDesk.Domain.Creator;

namespace WoollyDesk.Domain.Abstractions;

/// <summary>图像分析、标准化、ICO 编码和预览生成端口。实现不得修改源文件。</summary>
public interface ICreatorImageService
{
    Task<IconQualityReport> AnalyzeAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>将源图标准化为透明 RGBA PNG；输出目录必须已存在。</summary>
    Task NormalizeAsync(
        string sourcePath,
        string destinationPng,
        ImageNormalizationOptions options,
        CancellationToken cancellationToken = default);

    Task NormalizeAsync(
        string sourcePath,
        string destinationPng,
        ImageNormalizationOptions options,
        EdgeCleanupOptions? edgeCleanup,
        CancellationToken cancellationToken = default);

    /// <summary>从标准化 PNG 生成 16/24/32/48/64/128/256 七层 ICO。</summary>
    Task<IcoEncodeResult> EncodeIcoAsync(
        string normalizedPng,
        string destinationIco,
        CancellationToken cancellationToken = default);

    Task CreatePreviewAsync(
        IReadOnlyList<string> iconPaths,
        string destinationPng,
        bool dark,
        CancellationToken cancellationToken = default);
}

public interface ICreatorDraftStore
{
    string GetDraftDirectory(string draftId);

    Task SaveAsync(CreatorDraft draft, CancellationToken cancellationToken = default);

    Task<CreatorDraft?> LoadAsync(string draftId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CreatorDraftSummary>> ListAsync(CancellationToken cancellationToken = default);
}

public interface ICreatorThemePackager
{
    Task<CreatorPackageResult> BuildAsync(
        CreatorDraft draft,
        string outputZipPath,
        CancellationToken cancellationToken = default);
}