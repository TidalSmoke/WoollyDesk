using System.IO.Compression;
using System.Text;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Domain.Themes;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;

namespace WoollyDesk.Infrastructure.Creator;

/// <summary>
/// 将草稿打包成现有 V1.0 主题格式。只输出实际存在的分类；预览由草稿 ICO 重新渲染。
/// </summary>
public sealed class CreatorThemePackager : ICreatorThemePackager
{
    private readonly AppPaths _paths;
    private readonly ICreatorDraftStore _drafts;
    private readonly ICreatorImageService _images;

    public CreatorThemePackager(
        AppPaths paths,
        ICreatorDraftStore drafts,
        ICreatorImageService images)
    {
        _paths = paths;
        _drafts = drafts;
        _images = images;
    }

    public async Task<CreatorPackageResult> BuildAsync(
        CreatorDraft draft,
        string outputZipPath,
        CancellationToken cancellationToken = default)
    {
        if (draft is null || !draft.HasAnyCategory)
        {
            return new CreatorPackageResult(false, null, "请先至少导入一个分类素材。", []);
        }

        if (!PathSafety.IsValidThemeId(draft.ThemeId))
        {
            return new CreatorPackageResult(false, null, "主题 ID 只能包含小写字母、数字、点、下划线和连字符。", []);
        }

        if (!PathSafety.IsLocalAbsolutePath(outputZipPath) ||
            !string.Equals(Path.GetExtension(outputZipPath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            return new CreatorPackageResult(false, null, "导出路径必须是本地 .zip 文件。", []);
        }

        var staging = Path.Combine(_paths.StagingDirectory, "creator-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(staging, "theme");
        var draftRoot = _drafts.GetDraftDirectory(draft.DraftId);
        var warnings = new List<string>();

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "png"));
            Directory.CreateDirectory(Path.Combine(root, "ico"));
            Directory.CreateDirectory(Path.Combine(root, "previews"));

            var manifest = new ThemeManifest
            {
                SchemaVersion = "1.0",
                Id = draft.ThemeId,
                Name = draft.Name.Trim(),
                Version = draft.Version.Trim(),
                Author = string.IsNullOrWhiteSpace(draft.Author) ? null : draft.Author.Trim(),
                Description = string.IsNullOrWhiteSpace(draft.Description) ? null : draft.Description.Trim(),
                SeasonalTags = draft.SeasonalTags.Where(static t => !string.IsNullOrWhiteSpace(t)).ToList(),
                HolidayTags = draft.HolidayTags.Where(static t => !string.IsNullOrWhiteSpace(t)).ToList(),
                PreviewLight = "previews/light.png",
                PreviewDark = "previews/dark.png",
            };

            var iconPaths = new List<string>();
            var hasCustomCategory = false;
            foreach (var (key, asset) in draft.Categories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!CategoryCatalog.TryParse(key, out var category))
                {
                    warnings.Add($"已跳过未知分类：{key}");
                    continue;
                }

                var definition = CategoryCatalog.Find(category);
                var canonical = CategoryCatalog.ToKey(category);
                if (definition is { IsBuiltIn: false })
                {
                    hasCustomCategory = true;
                }

                var sourcePng = ResolveDraftPath(draftRoot, asset.ProcessedPngRelativePath);
                var sourceIco = ResolveDraftPath(draftRoot, asset.IcoRelativePath);

                if (sourcePng is null || sourceIco is null)
                {
                    return new CreatorPackageResult(false, null, $"分类 {canonical} 的草稿资源路径越界。", warnings);
                }

                var pngInfo = PngValidator.Inspect(sourcePng);
                var icoInfo = IcoValidator.Inspect(sourceIco);
                if (!pngInfo.IsValid)
                {
                    return new CreatorPackageResult(false, null, $"分类 {canonical} 的 PNG 无效：{pngInfo.Error}", warnings);
                }

                if (!icoInfo.IsValid)
                {
                    return new CreatorPackageResult(false, null, $"分类 {canonical} 的 ICO 无效：{icoInfo.Error}", warnings);
                }

                var pngName = $"folder_{canonical}.png";
                var icoName = $"folder_{canonical}.ico";
                File.Copy(sourcePng, Path.Combine(root, "png", pngName), overwrite: true);
                File.Copy(sourceIco, Path.Combine(root, "ico", icoName), overwrite: true);
                manifest.Categories[canonical] = $"ico/{icoName}";
                manifest.CategoryNames[canonical] = definition?.DisplayName ?? canonical;
                iconPaths.Add(Path.Combine(root, "ico", icoName));
            }

            if (manifest.Categories.Count == 0)
            {
                return new CreatorPackageResult(false, null, "没有可导出的标准分类。", warnings);
            }

            if (hasCustomCategory)
            {
                // Schema 1.1 增加 category_names；旧读取器会忽略该字段。
                manifest.SchemaVersion = "1.1";
            }

            var lightPreview = Path.Combine(root, "previews", "light.png");
            var darkPreview = Path.Combine(root, "previews", "dark.png");
            await _images.CreatePreviewAsync(iconPaths, lightPreview, dark: false, cancellationToken);
            await _images.CreatePreviewAsync(iconPaths, darkPreview, dark: true, cancellationToken);

            ThemeManifestFile.Save(root, manifest);
            var errors = ThemeValidator.Validate(manifest, root);
            if (errors.Count > 0)
            {
                return new CreatorPackageResult(false, null, string.Join(" ", errors), warnings);
            }

            var readme = $"""
                {manifest.Name} {manifest.Version}
                ================================
                由 WoollyDesk 创作工坊生成。
                分类数：{manifest.Categories.Count} / {CategoryCatalog.Count}
                作者：{manifest.Author ?? "未填写"}

                主题格式：WoollyDesk Theme V1.0
                """;
            File.WriteAllText(Path.Combine(root, "README.txt"), readme, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputZipPath))!);
            if (File.Exists(outputZipPath))
            {
                File.Delete(outputZipPath);
            }

            ZipFile.CreateFromDirectory(root, outputZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            var zipInfo = new FileInfo(outputZipPath);
            if (zipInfo.Length > SecureZipThemeInstaller.MaxZipBytes)
            {
                File.Delete(outputZipPath);
                return new CreatorPackageResult(false, null, "导出的主题包超过 200 MB 限制。", warnings);
            }

            return new CreatorPackageResult(true, outputZipPath, null, warnings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new CreatorPackageResult(false, null, "导出失败：" + ex.Message, warnings);
        }
        finally
        {
            TryDeleteStaging(staging);
        }
    }

    private static string? ResolveDraftPath(string draftRoot, string relativePath)
    {
        if (!PathSafety.IsSafeZipEntryName(relativePath))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(draftRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return PathSafety.IsPathWithin(full, draftRoot) && File.Exists(full) ? full : null;
    }

    private void TryDeleteStaging(string staging)
    {
        try
        {
            if (Directory.Exists(staging) && PathSafety.IsPathWithin(staging, _paths.StagingDirectory))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
        catch (Exception)
        {
            // 暂存清理失败不影响成功结果。
        }
    }
}