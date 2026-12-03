using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Themes;

namespace WoollyDesk.Application.Creator;

/// <summary>
/// 创作工坊用例：导入、质量检测、标准化、七尺寸 ICO、草稿保存、主题打包和安装。
/// 不直接操作真实桌面，也不覆盖已安装主题版本。
/// </summary>
public sealed class CreatorStudioService
{
    public const int BrushCanvasSize = 1024;

    private static readonly Regex ThemeIdPattern = new(
        "^[a-z0-9][a-z0-9._-]{0,63}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ICreatorImageService _images;
    private readonly ICreatorDraftStore _drafts;
    private readonly ICreatorThemePackager _packager;
    private readonly IThemeInstaller _installer;
    private readonly ILogger<CreatorStudioService> _logger;

    public CreatorStudioService(
        ICreatorImageService images,
        ICreatorDraftStore drafts,
        ICreatorThemePackager packager,
        IThemeInstaller installer,
        ILogger<CreatorStudioService> logger)
    {
        _images = images;
        _drafts = drafts;
        _packager = packager;
        _installer = installer;
        _logger = logger;
    }

    public async Task<CreatorDraft> CreateDraftAsync(
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        var displayName = string.IsNullOrWhiteSpace(name) ? "我的主题" : name.Trim();
        var themeId = Slug(displayName);
        if (themeId.Length == 0)
        {
            themeId = "my-theme";
        }

        var draft = new CreatorDraft
        {
            DraftId = Guid.NewGuid().ToString("N"),
            ThemeId = themeId,
            Name = displayName,
            Version = "1.0.0",
            Author = Environment.UserName,
            Description = string.Empty,
        };

        await _drafts.SaveAsync(draft, cancellationToken);
        return draft;
    }

    public Task<CreatorDraft?> LoadDraftAsync(string draftId, CancellationToken cancellationToken = default) =>
        _drafts.LoadAsync(draftId, cancellationToken);

    public Task<IReadOnlyList<CreatorDraftSummary>> ListDraftsAsync(CancellationToken cancellationToken = default) =>
        _drafts.ListAsync(cancellationToken);

    public Task SaveDraftAsync(CreatorDraft draft, CancellationToken cancellationToken = default) =>
        _drafts.SaveAsync(draft, cancellationToken);

    public string ResolveDraftPath(CreatorDraft draft, string relativePath)
    {
        var root = _drafts.GetDraftDirectory(draft.DraftId);
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!PathSafety.IsPathWithin(full, root))
        {
            throw new InvalidOperationException("草稿资源路径越界。");
        }

        return full;
    }

    public CategoryRecommendation RecommendCategory(string sourcePath)
    {
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(stem))
        {
            return new CategoryRecommendation(null, "无法从文件名识别分类，请手动选择。");
        }

        if (CategoryCatalog.TryParse(stem, out var exact))
        {
            return new CategoryRecommendation(exact, $"文件名匹配「{CategoryCatalog.DisplayNameOf(exact)}」。");
        }

        var normalized = Normalize(stem);
        var matches = new HashSet<CategoryId>();
        foreach (var definition in CategoryCatalog.All)
        {
            foreach (var keyword in definition.Aliases
                         .Concat(definition.Keywords)
                         .Concat([definition.DisplayName]))
            {
                var normalizedKeyword = Normalize(keyword);
                if (normalizedKeyword.Length >= 2 &&
                    normalized.Contains(normalizedKeyword, StringComparison.Ordinal))
                {
                    matches.Add(definition.Id);
                    break;
                }
            }
        }

        if (matches.Count == 1)
        {
            var category = matches.Single();
            return new CategoryRecommendation(category, $"文件名关键词匹配「{CategoryCatalog.DisplayNameOf(category)}」。");
        }

        return matches.Count > 1
            ? new CategoryRecommendation(null, "文件名同时匹配多个分类，请手动选择，避免静默覆盖。")
            : new CategoryRecommendation(null, "未从文件名识别分类，请手动选择。");
    }

    public async Task<CreatorAssetResult> ImportAssetAsync(
        CreatorDraft draft,
        CategoryId category,
        string sourcePath,
        ImageNormalizationOptions? options = null,
        EdgeCleanupOptions? edgeCleanup = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (!PathSafety.IsLocalAbsolutePath(sourcePath) || !File.Exists(sourcePath))
        {
            return new CreatorAssetResult(false, "素材必须是已存在的本地文件。", category, null);
        }

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension is not (".png" or ".ico"))
        {
            return new CreatorAssetResult(false, "仅支持 PNG 或 ICO 素材。", category, null);
        }

        var key = CategoryCatalog.ToKey(category);
        var draftRoot = _drafts.GetDraftDirectory(draft.DraftId);
        var sources = Path.Combine(draftRoot, "Sources");
        var processed = Path.Combine(draftRoot, "Processed");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(processed);

        IconQualityReport quality;
        try
        {
            quality = await _images.AnalyzeAsync(sourcePath, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "素材分析失败：{Path}", sourcePath);
            return new CreatorAssetResult(false, "无法解码素材：" + ex.Message, category, null);
        }

        if (!quality.CanUse)
        {
            return new CreatorAssetResult(
                false,
                string.Join(" ", quality.Issues.Where(static i => i.Severity == IconQualitySeverity.Error).Select(static i => i.Message)),
                category,
                null);
        }

        // 替换已有分类时使用新文件名，保证撤销仍能指回旧素材。
        var suffix = draft.Categories.ContainsKey(key) ? "-" + Guid.NewGuid().ToString("N") : string.Empty;
        var sourceCopy = Path.Combine(sources, key + suffix + extension);
        var processedPng = Path.Combine(processed, key + suffix + ".png");
        var processedIco = Path.Combine(processed, key + suffix + ".ico");

        try
        {
            if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(sourceCopy), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourcePath, sourceCopy, overwrite: true);
            }

            var normalization = options ?? ImageNormalizationOptions.Default;
            var cleanup = edgeCleanup ?? EdgeCleanupOptions.Default;
            await _images.NormalizeAsync(
                sourceCopy,
                processedPng,
                normalization,
                cleanup,
                cancellationToken);

            var ico = await _images.EncodeIcoAsync(processedPng, processedIco, cancellationToken);
            if (!ico.Success)
            {
                TryDelete(processedPng);
                return new CreatorAssetResult(false, ico.Error ?? "ICO 编码失败。", category, null);
            }

            var asset = new CreatorDraftAsset(
                key,
                ToRelative(draftRoot, sourceCopy),
                ToRelative(draftRoot, processedPng),
                ToRelative(draftRoot, processedIco),
                Path.GetFileName(sourcePath),
                quality)
            {
                Normalization = normalization,
                EdgeCleanup = cleanup,
            };

            draft.Categories[key] = asset;
            await _drafts.SaveAsync(draft, cancellationToken);
            return new CreatorAssetResult(true, null, category, asset);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "素材导入失败：{Path}", sourcePath);
            return new CreatorAssetResult(false, "素材导入失败：" + ex.Message, category, null);
        }
    }

    public async Task<CreatorAssetResult> ReprocessAssetAsync(
        CreatorDraft draft,
        CategoryId category,
        ImageNormalizationOptions options,
        EdgeCleanupOptions edgeCleanup,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var key = CategoryCatalog.ToKey(category);
        if (!draft.Categories.TryGetValue(key, out var asset))
        {
            return new CreatorAssetResult(false, "该分类还没有素材。", category, null);
        }

        string source;
        string oldProcessedPng;
        string oldProcessedIco;
        try
        {
            source = ResolveDraftPath(draft, asset.SourceRelativePath);
            oldProcessedPng = ResolveDraftPath(draft, asset.ProcessedPngRelativePath);
            oldProcessedIco = ResolveDraftPath(draft, asset.IcoRelativePath);
        }
        catch (Exception ex)
        {
            return new CreatorAssetResult(false, "草稿资源路径无效：" + ex.Message, category, null);
        }

        var suffix = "-" + Guid.NewGuid().ToString("N");
        var processedPng = Path.Combine(
            Path.GetDirectoryName(oldProcessedPng)!,
            Path.GetFileNameWithoutExtension(oldProcessedPng) + suffix + ".png");
        var processedIco = Path.Combine(
            Path.GetDirectoryName(oldProcessedIco)!,
            Path.GetFileNameWithoutExtension(oldProcessedIco) + suffix + ".ico");

        try
        {
            var quality = await _images.AnalyzeAsync(source, cancellationToken);
            if (!quality.CanUse)
            {
                return new CreatorAssetResult(false, "源素材已不可用，无法重新处理。", category, null);
            }

            try
            {
                await _images.NormalizeAsync(source, processedPng, options, edgeCleanup, cancellationToken);
                var ico = await _images.EncodeIcoAsync(processedPng, processedIco, cancellationToken);
                if (!ico.Success)
                {
                    TryDelete(processedPng);
                    return new CreatorAssetResult(false, ico.Error ?? "ICO 编码失败。", category, null);
                }
            }
            catch
            {
                TryDelete(processedPng);
                TryDelete(processedIco);
                throw;
            }

            var updated = asset with
            {
                Quality = quality,
                ProcessedPngRelativePath = ToRelative(_drafts.GetDraftDirectory(draft.DraftId), processedPng),
                IcoRelativePath = ToRelative(_drafts.GetDraftDirectory(draft.DraftId), processedIco),
                Normalization = options,
                EdgeCleanup = edgeCleanup,
                BrushBaseRelativePath = null,
                BrushMaskRelativePath = null,
            };
            draft.Categories[key] = updated;
            await _drafts.SaveAsync(draft, cancellationToken);
            return new CreatorAssetResult(true, null, category, updated);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "重新处理素材失败：{Category}", category);
            return new CreatorAssetResult(false, "重新处理失败：" + ex.Message, category, null);
        }
    }

    public async Task<BrushSessionResult> BeginBrushAsync(
        CreatorDraft draft,
        CategoryId category,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var key = CategoryCatalog.ToKey(category);
        if (!draft.Categories.TryGetValue(key, out var asset))
        {
            return new BrushSessionResult(false, "该分类还没有素材。", null, null, null, 0, 0);
        }

        var draftRoot = _drafts.GetDraftDirectory(draft.DraftId);
        try
        {
            var processedPng = ResolveDraftPath(draft, asset.ProcessedPngRelativePath);
            string basePath;
            string maskPath;

            if (!string.IsNullOrWhiteSpace(asset.BrushBaseRelativePath) &&
                !string.IsNullOrWhiteSpace(asset.BrushMaskRelativePath))
            {
                basePath = ResolveDraftPath(draft, asset.BrushBaseRelativePath);
                maskPath = ResolveDraftPath(draft, asset.BrushMaskRelativePath);
            }
            else
            {
                var suffix = "-" + Guid.NewGuid().ToString("N");
                var processedDirectory = Path.GetDirectoryName(processedPng)!;
                basePath = Path.Combine(processedDirectory, key + "-brushbase" + suffix + ".png");
                maskPath = Path.Combine(processedDirectory, key + "-mask" + suffix + ".png");

                if (!string.Equals(
                        Path.GetFullPath(processedPng),
                        Path.GetFullPath(basePath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(processedPng, basePath, overwrite: false);
                }

                await _images.CreateOpaqueMaskAsync(
                    maskPath,
                    BrushCanvasSize,
                    BrushCanvasSize,
                    cancellationToken);

                asset = asset with
                {
                    BrushBaseRelativePath = ToRelative(draftRoot, basePath),
                    BrushMaskRelativePath = ToRelative(draftRoot, maskPath),
                };
                draft.Categories[key] = asset;
                await _drafts.SaveAsync(draft, cancellationToken);
            }

            var mask = await _images.ReadMaskAsync(
                maskPath,
                BrushCanvasSize,
                BrushCanvasSize,
                cancellationToken);

            return new BrushSessionResult(
                true,
                null,
                basePath,
                maskPath,
                mask,
                BrushCanvasSize,
                BrushCanvasSize);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "初始化手绘画笔失败：{Category}", category);
            return new BrushSessionResult(false, "无法初始化手绘画笔：" + ex.Message, null, null, null, 0, 0);
        }
    }

    public async Task<CreatorAssetResult> ApplyBrushAsync(
        CreatorDraft draft,
        CategoryId category,
        byte[] mask,
        int width,
        int height,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(mask);

        if (width != BrushCanvasSize || height != BrushCanvasSize || mask.Length != width * height)
        {
            return new CreatorAssetResult(false, "画笔蒙版尺寸无效。", category, null);
        }

        var key = CategoryCatalog.ToKey(category);
        if (!draft.Categories.TryGetValue(key, out var asset))
        {
            return new CreatorAssetResult(false, "该分类还没有素材。", category, null);
        }

        if (string.IsNullOrWhiteSpace(asset.BrushBaseRelativePath) ||
            string.IsNullOrWhiteSpace(asset.BrushMaskRelativePath))
        {
            return new CreatorAssetResult(false, "请先启用手绘画笔。", category, null);
        }

        var draftRoot = _drafts.GetDraftDirectory(draft.DraftId);
        try
        {
            var basePath = ResolveDraftPath(draft, asset.BrushBaseRelativePath);
            var oldMaskPath = ResolveDraftPath(draft, asset.BrushMaskRelativePath);
            var processedDirectory = Path.GetDirectoryName(oldMaskPath)!;
            var suffix = "-" + Guid.NewGuid().ToString("N");
            var maskPath = Path.Combine(processedDirectory, key + "-mask" + suffix + ".png");
            var processedPng = Path.Combine(processedDirectory, key + "-brush" + suffix + ".png");
            var processedIco = Path.Combine(processedDirectory, key + "-brush" + suffix + ".ico");

            await _images.SaveMaskAsync(mask, width, height, maskPath, cancellationToken);
            await _images.ApplyMaskAsync(basePath, maskPath, processedPng, cancellationToken);
            var ico = await _images.EncodeIcoAsync(processedPng, processedIco, cancellationToken);
            if (!ico.Success)
            {
                TryDelete(maskPath);
                TryDelete(processedPng);
                TryDelete(processedIco);
                return new CreatorAssetResult(false, ico.Error ?? "ICO 编码失败。", category, null);
            }

            var updated = asset with
            {
                ProcessedPngRelativePath = ToRelative(draftRoot, processedPng),
                IcoRelativePath = ToRelative(draftRoot, processedIco),
                BrushMaskRelativePath = ToRelative(draftRoot, maskPath),
            };
            draft.Categories[key] = updated;
            await _drafts.SaveAsync(draft, cancellationToken);
            return new CreatorAssetResult(true, null, category, updated);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "应用手绘画笔失败：{Category}", category);
            return new CreatorAssetResult(false, "应用画笔失败：" + ex.Message, category, null);
        }
    }

    public async Task<CreatorDraft> CreateDraftFromThemeAsync(
        InstalledTheme theme,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var draft = await CreateDraftAsync(theme.Name + " 创作版", cancellationToken);
        draft.ThemeId = Slug(theme.ThemeId + "-custom");
        draft.Name = theme.Name + " 创作版";
        draft.Version = "1.0.0";
        draft.Author = theme.Manifest.Author;
        draft.Description = theme.Manifest.Description;
        draft.SeasonalTags = [.. theme.Manifest.SeasonalTags];
        draft.HolidayTags = [.. theme.Manifest.HolidayTags];

        foreach (var (key, relative) in theme.Manifest.Categories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CategoryCatalog.TryParse(key, out var category))
            {
                continue;
            }

            var pngRelative = $"png/folder_{CategoryCatalog.ToKey(category)}.png";
            var candidates = new[] { pngRelative, relative };
            string? source = null;
            foreach (var candidate in candidates)
            {
                if (!PathSafety.IsSafeZipEntryName(candidate))
                {
                    continue;
                }

                var full = Path.GetFullPath(
                    Path.Combine(theme.InstallPath, candidate.Replace('/', Path.DirectorySeparatorChar)));
                if (PathSafety.IsPathWithin(full, theme.InstallPath) && File.Exists(full))
                {
                    source = full;
                    break;
                }
            }

            if (source is null)
            {
                continue;
            }

            var imported = await ImportAssetAsync(
                draft,
                category,
                source,
                ImageNormalizationOptions.Default,
                EdgeCleanupOptions.Default,
                cancellationToken);
            if (!imported.Success)
            {
                _logger.LogWarning("从主题复制分类失败：{Theme} {Category} {Error}", theme.ThemeId, key, imported.Error);
            }
        }

        await _drafts.SaveAsync(draft, cancellationToken);
        return draft;
    }

    public Task<CreatorAssetResult> RemoveAssetAsync(
        CreatorDraft draft,
        CategoryId category,
        CancellationToken cancellationToken = default)
    {
        var key = CategoryCatalog.ToKey(category);
        var removed = draft.Categories.Remove(key);
        if (!removed)
        {
            return Task.FromResult(new CreatorAssetResult(false, "该分类还没有素材。", category, null));
        }

        return SaveAndReturnAsync(draft, category, cancellationToken);
    }

    public Task<CreatorPackageResult> ExportAsync(
        CreatorDraft draft,
        string outputZipPath,
        CancellationToken cancellationToken = default) =>
        _packager.BuildAsync(draft, outputZipPath, cancellationToken);

    public Task<ThemeImportResult> InstallAsync(
        string zipPath,
        CancellationToken cancellationToken = default) =>
        _installer.ImportFromZipAsync(zipPath, cancellationToken);

    private async Task<CreatorAssetResult> SaveAndReturnAsync(
        CreatorDraft draft,
        CategoryId category,
        CancellationToken cancellationToken)
    {
        await _drafts.SaveAsync(draft, cancellationToken);
        return new CreatorAssetResult(true, null, category, null);
    }

    private static string ToRelative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string Normalize(string value)
    {
        var buffer = new char[value.Length];
        var length = 0;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || ch is '/' or '\\' or '-' or '_' or '.')
            {
                continue;
            }

            buffer[length++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer, 0, length);
    }

    private static string Slug(string value)
    {
        var lower = value.Trim().ToLowerInvariant();
        var chars = lower.Select(static ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        if (!ThemeIdPattern.IsMatch(slug))
        {
            return "my-theme";
        }

        return slug[..Math.Min(slug.Length, 64)];
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 清理失败不影响错误返回。
        }
    }
}