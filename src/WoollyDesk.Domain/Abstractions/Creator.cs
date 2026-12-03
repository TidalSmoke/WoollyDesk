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

    /// <summary>创建全不透明的灰度蒙版 PNG，用于手动画笔的初始状态。</summary>
    Task CreateOpaqueMaskAsync(
        string destinationPng,
        int width,
        int height,
        CancellationToken cancellationToken = default);

    /// <summary>读取灰度蒙版为 8 位缓冲区；尺寸不符时拒绝。</summary>
    Task<byte[]> ReadMaskAsync(
        string maskPng,
        int width,
        int height,
        CancellationToken cancellationToken = default);

    /// <summary>保存 8 位蒙版；只写应用私有草稿目录。</summary>
    Task SaveMaskAsync(
        byte[] mask,
        int width,
        int height,
        string destinationPng,
        CancellationToken cancellationToken = default);

    /// <summary>按蒙版合成新的 PNG；底图与蒙版均不被修改。</summary>
    Task ApplyMaskAsync(
        string basePng,
        string maskPng,
        string destinationPng,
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

/// <summary>个人图标库：独立保存标准化 PNG/ICO 副本，供不同草稿复用。</summary>
public interface IPersonalIconLibraryStore
{
    Task<IReadOnlyList<PersonalIconEntry>> ListAsync(CancellationToken cancellationToken = default);

    Task<PersonalIconEntry?> GetAsync(string iconId, CancellationToken cancellationToken = default);

    Task<PersonalIconEntry> AddAsync(
        string name,
        string categoryKey,
        string sourcePngPath,
        string sourceIcoPath,
        string sourceFileName,
        CancellationToken cancellationToken = default);

    /// <summary>移除时移动到 RemovedIconLibrary，不直接删除用户可见库资源。</summary>
    Task<bool> RemoveAsync(string iconId, CancellationToken cancellationToken = default);

    string GetPngPath(PersonalIconEntry entry);

    string GetIcoPath(PersonalIconEntry entry);
}