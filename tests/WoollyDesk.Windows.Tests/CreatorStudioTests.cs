using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Creator;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Infrastructure.Creator;
using WoollyDesk.Infrastructure.Imaging;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class CreatorStudioTests
{
    [Fact]
    public async Task AnalyzeAndNormalize_TransparentPng_Produces1024TransparentAsset()
    {
        using var temp = new TemporaryDirectory("creator-normalize");
        var service = CreateImageService();
        var source = Asset("bunny.png");

        var report = await service.AnalyzeAsync(source);
        Assert.True(report.CanUse, string.Join(" ", report.Issues.Select(static i => i.Message)));
        Assert.Equal(512, report.Width);
        Assert.True(report.TransparentRatio > 0);
        Assert.NotNull(report.SubjectBounds);

        var output = Path.Combine(temp.Path, "normalized.png");
        await service.NormalizeAsync(source, output, ImageNormalizationOptions.Default);

        var png = PngValidator.Inspect(output);
        Assert.True(png.IsValid, png.Error);
        Assert.Equal(1024, png.Width);
        Assert.Equal(1024, png.Height);

        var normalized = await service.AnalyzeAsync(output);
        Assert.True(normalized.CanUse, string.Join(" ", normalized.Issues.Select(static i => i.Message)));
        Assert.NotNull(normalized.SubjectBounds);
    }

    [Fact]
    public async Task EncodeIco_ProducesSevenRealLayers()
    {
        using var temp = new TemporaryDirectory("creator-ico");
        var service = CreateImageService();
        var normalized = Path.Combine(temp.Path, "normalized.png");
        await service.NormalizeAsync(Asset("bunny.png"), normalized, ImageNormalizationOptions.Default);

        var icoPath = Path.Combine(temp.Path, "folder_study.ico");
        var result = await service.EncodeIcoAsync(normalized, icoPath);

        Assert.True(result.Success, result.Error);
        var info = IcoValidator.Inspect(icoPath);
        Assert.True(info.IsValid, info.Error);
        Assert.Equal([16, 24, 32, 48, 64, 128, 256], info.Sizes);
        Assert.True(new FileInfo(icoPath).Length > 0);
    }

    [Fact]
    public async Task IcoSource_CanBeImportedAndNormalized()
    {
        using var temp = new TemporaryDirectory("creator-ico-import");
        var service = CreateImageService();
        var normalized = Path.Combine(temp.Path, "normalized.png");
        await service.NormalizeAsync(Asset("bunny.png"), normalized, ImageNormalizationOptions.Default);
        var icoPath = Path.Combine(temp.Path, "source.ico");
        var encoded = await service.EncodeIcoAsync(normalized, icoPath);
        Assert.True(encoded.Success, encoded.Error);

        var report = await service.AnalyzeAsync(icoPath);
        Assert.True(report.CanUse, string.Join(" ", report.Issues.Select(static i => i.Message)));
        Assert.True(report.Width >= 256);

        var fromIco = Path.Combine(temp.Path, "from-ico.png");
        await service.NormalizeAsync(icoPath, fromIco, ImageNormalizationOptions.Default);
        Assert.True(PngValidator.Inspect(fromIco).IsValid);
    }

    [Fact]
    public async Task EdgeCleanup_ReducesWhiteHaloWithoutRemovingWhiteSubject()
    {
        using var temp = new TemporaryDirectory("creator-halo");
        var service = CreateImageService();
        var baseline = Path.Combine(temp.Path, "baseline.png");
        var cleaned = Path.Combine(temp.Path, "cleaned.png");

        await service.NormalizeAsync(
            Asset("white-halo.png"),
            baseline,
            ImageNormalizationOptions.Default,
            new EdgeCleanupOptions(Enabled: false));
        await service.NormalizeAsync(
            Asset("white-halo.png"),
            cleaned,
            ImageNormalizationOptions.Default,
            new EdgeCleanupOptions(Strength: 1.0, AlphaCutoff: 128));

        var baselineReport = await service.AnalyzeAsync(baseline);
        var cleanedReport = await service.AnalyzeAsync(cleaned);

        Assert.True(cleanedReport.SemiTransparentRatio < baselineReport.SemiTransparentRatio);

        // 白色主体本身仍应保留，只清理透明边缘。
        var bunny = Path.Combine(temp.Path, "bunny.png");
        await service.NormalizeAsync(
            Asset("bunny.png"),
            bunny,
            ImageNormalizationOptions.Default,
            new EdgeCleanupOptions(Strength: 1.0, AlphaCutoff: 128));
        var bunnyReport = await service.AnalyzeAsync(bunny);
        Assert.True(bunnyReport.CanUse);
        Assert.True(bunnyReport.SubjectBounds is { Width: > 200 });
    }

    [Fact]
    public async Task Reprocess_UsesSourceAndPersistsParameters()
    {
        using var workspace = new TestWorkspace("creator-reprocess");
        var images = CreateImageService();
        var drafts = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, drafts, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            drafts,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);

        var draft = await studio.CreateDraftAsync("reprocess");
        var imported = await studio.ImportAssetAsync(draft, CategoryId.Study, Asset("bunny.png"));
        Assert.True(imported.Success, imported.Error);
        var before = Assert.Single(draft.Categories).Value;

        var options = new ImageNormalizationOptions(PaddingRatio: 0.16, Scale: 0.8);
        var reprocessed = await studio.ReprocessAssetAsync(
            draft,
            CategoryId.Study,
            options,
            new EdgeCleanupOptions(Strength: 0.8, AlphaCutoff: 128));

        Assert.True(reprocessed.Success, reprocessed.Error);
        var after = Assert.Single(draft.Categories).Value;
        Assert.Equal(options, after.Normalization);
        Assert.Equal(0.8, after.EdgeCleanup.Strength);
        Assert.Equal(before.SourceRelativePath, after.SourceRelativePath);
        Assert.NotEqual(before.ProcessedPngRelativePath, after.ProcessedPngRelativePath);
        Assert.True(File.Exists(studio.ResolveDraftPath(draft, before.ProcessedPngRelativePath)));
        Assert.True(File.Exists(studio.ResolveDraftPath(draft, after.ProcessedPngRelativePath)));
    }

    [Fact]
    public async Task Analyze_FullyTransparentPng_IsRejected()
    {
        var service = CreateImageService();
        var report = await service.AnalyzeAsync(Asset("transparent.png"));

        Assert.False(report.CanUse);
        Assert.Contains(report.Issues, static issue => issue.Severity == IconQualitySeverity.Error);
    }

    [Fact]
    public async Task Analyze_OpaquePng_WarnsAboutTransparentBackground()
    {
        var service = CreateImageService();
        var report = await service.AnalyzeAsync(Asset("opaque-checker.png"));

        Assert.False(report.HasAlpha);
        Assert.Contains(report.Issues, static issue => issue.Code == "opaque-background");
    }

    [Fact]
    public async Task Analyze_WhiteHalo_IsReportedAsSuspected()
    {
        var service = CreateImageService();
        var report = await service.AnalyzeAsync(Asset("white-halo.png"));

        Assert.Contains(report.Issues, static issue => issue.Code == "suspected-white-fringe");
    }

    [Fact]
    public async Task Normalize_NonSquareImage_KeepsAspectInsideSquareCanvas()
    {
        using var temp = new TemporaryDirectory("creator-wide");
        var service = CreateImageService();
        var output = Path.Combine(temp.Path, "wide.png");

        await service.NormalizeAsync(Asset("wide.png"), output, ImageNormalizationOptions.Default);

        var png = PngValidator.Inspect(output);
        Assert.True(png.IsValid, png.Error);
        Assert.Equal(1024, png.Width);
        Assert.Equal(1024, png.Height);
        var report = await service.AnalyzeAsync(output);
        var bounds = Assert.IsType<PixelBounds>(report.SubjectBounds);
        Assert.True(bounds.Width < bounds.Height);
    }

    [Fact]
    public async Task Draft_Export_Reimport_CompletesP0Loop()
    {
        using var workspace = new TestWorkspace("creator-loop");
        var images = CreateImageService();
        var drafts = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, drafts, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            drafts,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);

        var draft = await studio.CreateDraftAsync("兔子主题");
        var imported = await studio.ImportAssetAsync(draft, CategoryId.Study, Asset("bunny.png"));
        Assert.True(imported.Success, imported.Error);
        Assert.Single(draft.Categories);

        var zipPath = Path.Combine(workspace.TempRoot, "bunny-theme.zip");
        var package = await studio.ExportAsync(draft, zipPath);
        Assert.True(package.Success, package.Error);
        Assert.True(File.Exists(zipPath));

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            Assert.Single(archive.Entries, static entry => entry.FullName == "theme.json");
            Assert.DoesNotContain(archive.Entries, static entry => entry.FullName.Contains("..", StringComparison.Ordinal));
            Assert.Contains(archive.Entries, static entry => entry.FullName == "ico/folder_study.ico");
            Assert.Contains(archive.Entries, static entry => entry.FullName == "previews/light.png");
            Assert.Contains(archive.Entries, static entry => entry.FullName == "previews/dark.png");
        }

        var importedTheme = await studio.InstallAsync(zipPath);
        Assert.True(importedTheme.Success, importedTheme.Error);
        Assert.NotNull(importedTheme.Theme);
        Assert.Equal("study", importedTheme.Theme!.Manifest.Categories.Keys.Single());
        Assert.True(Directory.Exists(importedTheme.Theme.InstallPath));
        Assert.Equal("1.0", importedTheme.Theme.Manifest.SchemaVersion);
    }

    [Fact]
    public async Task FullTheme_WithAllTenCategories_ExportsAndReimports()
    {
        using var workspace = new TestWorkspace("creator-full-theme");
        var images = CreateImageService();
        var drafts = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, drafts, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            drafts,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);

        var draft = await studio.CreateDraftAsync("FULL_THEME");
        draft.ThemeId = "full-theme";
        foreach (var category in CategoryCatalog.All)
        {
            var result = await studio.ImportAssetAsync(draft, category.Id, Asset("bunny.png"));
            Assert.True(result.Success, result.Error);
        }

        var zipPath = Path.Combine(workspace.TempRoot, "full-theme.zip");
        var package = await studio.ExportAsync(draft, zipPath);
        Assert.True(package.Success, package.Error);

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            Assert.Equal(10, archive.Entries.Count(static entry => entry.FullName.StartsWith("ico/", StringComparison.Ordinal)));
        }

        var imported = await studio.InstallAsync(zipPath);
        Assert.True(imported.Success, imported.Error);
        Assert.Equal(10, imported.Theme!.Manifest.Categories.Count);
        Assert.Equal("1.0", imported.Theme.Manifest.SchemaVersion);
    }

    [Fact]
    public async Task CreateDraftFromInstalledTheme_CopiesCategoriesWithoutOverwritingTheme()
    {
        using var workspace = new TestWorkspace("creator-edit-theme");
        var sourceRoot = workspace.InstallTestTheme("source-theme");
        Directory.CreateDirectory(Path.Combine(sourceRoot, "png"));
        File.Copy(Asset("bunny.png"), Path.Combine(sourceRoot, "png", "folder_study.png"), overwrite: true);
        var repository = new FileSystemThemeRepository(workspace.Paths);
        var sourceTheme = await repository.GetAsync("source-theme");
        Assert.NotNull(sourceTheme);

        var images = CreateImageService();
        var drafts = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, drafts, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            drafts,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);

        var draft = await studio.CreateDraftFromThemeAsync(sourceTheme!);

        Assert.Equal("source-theme-custom", draft.ThemeId);
        Assert.Contains("source-theme", draft.Name);
        Assert.Single(draft.Categories);
        Assert.NotNull(await repository.GetAsync("source-theme"));
        Assert.True(File.Exists(studio.ResolveDraftPath(draft, Assert.Single(draft.Categories).Value.ProcessedPngRelativePath)));
    }

    [Fact]
    public async Task DraftStore_ListsSavedDraft()
    {
        using var workspace = new TestWorkspace("creator-draft-list");
        var store = new FileSystemCreatorDraftStore(workspace.Paths);
        var draft = new CreatorDraft
        {
            DraftId = Guid.NewGuid().ToString("N"),
            ThemeId = "draft-theme",
            Name = "草稿",
        };
        draft.Categories[CategoryCatalog.ToKey(CategoryId.Study)] = new CreatorDraftAsset(
            "study",
            "Sources/study.png",
            "Processed/study.png",
            "Processed/study.ico",
            "study.png",
            new IconQualityReport(1, 1, true, 1, 0, 0, false, null, 0, 0, 0, []));

        await store.SaveAsync(draft);
        var loaded = await store.LoadAsync(draft.DraftId);
        var list = await store.ListAsync();

        Assert.NotNull(loaded);
        Assert.Equal("草稿", loaded!.Name);
        Assert.Contains(list, item => item.DraftId == draft.DraftId && item.CategoryCount == 1);
    }

    [Fact]
    public void Recommendation_UsesFileNameAndRequiresManualChoiceOnConflict()
    {
        using var workspace = new TestWorkspace("creator-recommend");
        var images = CreateImageService();
        var store = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, store, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            store,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);

        Assert.Equal(CategoryId.Study, studio.RecommendCategory("folder_study.png").Category);
        Assert.Null(studio.RecommendCategory("unknown-xyz.png").Category);
        Assert.Null(studio.RecommendCategory("study-games.png").Category);
    }

    [Fact]
    public async Task BrushMask_EraseAndRestore_ChangesAlphaAndKeepsBaseImmutable()
    {
        using var workspace = new TestWorkspace("creator-brush");
        var images = CreateImageService();
        var (studio, _) = CreateStudio(workspace, images);
        var draft = await studio.CreateDraftAsync("brush");
        var imported = await studio.ImportAssetAsync(draft, CategoryId.Study, Asset("bunny.png"));
        Assert.True(imported.Success, imported.Error);
        var asset = Assert.Single(draft.Categories).Value;
        var originalProcessed = studio.ResolveDraftPath(draft, asset.ProcessedPngRelativePath);
        var baseline = await images.AnalyzeAsync(originalProcessed);

        var session = await studio.BeginBrushAsync(draft, CategoryId.Study);
        Assert.True(session.Success, session.Error);
        Assert.NotNull(session.BasePngPath);
        Assert.NotNull(session.Mask);
        Assert.Equal(CreatorStudioService.BrushCanvasSize * CreatorStudioService.BrushCanvasSize, session.Mask!.Length);
        Assert.All(session.Mask, static value => Assert.Equal(byte.MaxValue, value));
        var baseHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(session.BasePngPath!)));

        var erasedMask = (byte[])session.Mask.Clone();
        EraseMaskRegion(erasedMask, 380, 380, 640, 640, 0);
        var erased = await studio.ApplyBrushAsync(
            draft,
            CategoryId.Study,
            erasedMask,
            CreatorStudioService.BrushCanvasSize,
            CreatorStudioService.BrushCanvasSize);
        Assert.True(erased.Success, erased.Error);
        var erasedPath = studio.ResolveDraftPath(draft, Assert.Single(draft.Categories).Value.ProcessedPngRelativePath);
        var erasedReport = await images.AnalyzeAsync(erasedPath);
        Assert.True(erasedReport.OpaqueRatio < baseline.OpaqueRatio);
        Assert.Equal(baseHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(session.BasePngPath!))));
        Assert.True(File.Exists(originalProcessed));

        var restoreSession = await studio.BeginBrushAsync(draft, CategoryId.Study);
        Assert.True(restoreSession.Success, restoreSession.Error);
        var restoredMask = (byte[])restoreSession.Mask!.Clone();
        EraseMaskRegion(restoredMask, 380, 380, 640, 640, 255);
        var restored = await studio.ApplyBrushAsync(
            draft,
            CategoryId.Study,
            restoredMask,
            CreatorStudioService.BrushCanvasSize,
            CreatorStudioService.BrushCanvasSize);
        Assert.True(restored.Success, restored.Error);
        var restoredPath = studio.ResolveDraftPath(draft, Assert.Single(draft.Categories).Value.ProcessedPngRelativePath);
        var restoredReport = await images.AnalyzeAsync(restoredPath);
        Assert.True(restoredReport.OpaqueRatio > erasedReport.OpaqueRatio);
    }

    [Fact]
    public async Task PersonalLibrary_SavesIndependentCopyAndImportsIntoNewDraft()
    {
        using var workspace = new TestWorkspace("creator-library");
        var images = CreateImageService();
        var (studio, _) = CreateStudio(workspace, images);
        var library = new PersonalIconLibraryService(
            new FileSystemPersonalIconLibraryStore(workspace.Paths),
            studio,
            NullLogger<PersonalIconLibraryService>.Instance);

        var draft = await studio.CreateDraftAsync("library-source");
        var imported = await studio.ImportAssetAsync(draft, CategoryId.Study, Asset("bunny.png"));
        Assert.True(imported.Success, imported.Error);

        var saved = await library.SaveCurrentAsync(draft, CategoryId.Study, "兔子收藏");
        Assert.True(saved.Success, saved.Error);
        var entry = Assert.IsType<PersonalIconEntry>(saved.Entry);
        var pngPath = library.GetPngPath(entry);
        Assert.True(File.Exists(pngPath));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(pngPath)!, "icon.ico")));
        Assert.Single(await library.ListAsync());

        // 删除源草稿目录后，图标库副本仍然可用。
        Directory.Delete(studio.ResolveDraftPath(draft, "Sources"), recursive: true);
        Assert.True(File.Exists(pngPath));

        var target = await studio.CreateDraftAsync("library-target");
        var reused = await library.ImportAsync(target, CategoryId.Project, entry);
        Assert.True(reused.Success, reused.Error);
        Assert.True(target.Categories.ContainsKey("project"));
    }

    [Fact]
    public async Task CustomCategory_ExportsSchema11WithNamesAndReimports()
    {
        try
        {
            CategoryCatalog.SetCustomCategories(
            [
                new CustomCategoryDefinition("travel", "旅行 / 相册", ["旅行", "trip"]),
            ]);

            using var workspace = new TestWorkspace("creator-custom-category");
            var images = CreateImageService();
            var (studio, _) = CreateStudio(workspace, images);
            var draft = await studio.CreateDraftAsync("自定义分类主题");
            var category = new CategoryId("travel");

            var imported = await studio.ImportAssetAsync(draft, category, Asset("bunny.png"));
            Assert.True(imported.Success, imported.Error);

            var zipPath = Path.Combine(workspace.TempRoot, "custom-theme.zip");
            var package = await studio.ExportAsync(draft, zipPath);
            Assert.True(package.Success, package.Error);

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var manifestEntry = Assert.Single(archive.Entries, entry => entry.FullName == "theme.json");
                using var stream = manifestEntry.Open();
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                Assert.Equal("1.1", root.GetProperty("schema_version").GetString());
                Assert.Equal("travel", root.GetProperty("categories").EnumerateObject().Single().Name);
                Assert.Equal("旅行 / 相册", root.GetProperty("category_names").GetProperty("travel").GetString());
            }

            var installed = await studio.InstallAsync(zipPath);
            Assert.True(installed.Success, installed.Error);
            Assert.Equal("1.1", installed.Theme!.Manifest.SchemaVersion);
            Assert.Equal("旅行 / 相册", installed.Theme.Manifest.CategoryNames["travel"]);
        }
        finally
        {
            CategoryCatalog.SetCustomCategories(null);
        }
    }

    [Fact]
    public async Task CustomCategoryStore_PersistsValidDefinitionsAndDropsReserved()
    {
        using var workspace = new TestWorkspace("creator-custom-store");
        var store = new FileSystemCustomCategoryStore(workspace.Paths);

        await store.SaveAsync(
        [
            new CustomCategoryDefinition("travel", "旅行 / 相册", ["trips"]),
            new CustomCategoryDefinition("study", "重复内置", []),
            new CustomCategoryDefinition("../escape", "非法", []),
        ]);

        var loaded = await store.LoadAsync();
        var definition = Assert.Single(loaded);
        Assert.Equal("travel", definition.Key);
        Assert.Equal("旅行 / 相册", definition.DisplayName);
        Assert.Contains("trips", definition.Keywords);
    }

    [Fact]
    public async Task PersonalLibrary_RemoveArchivesEntryWithoutTouchingDraft()
    {
        using var workspace = new TestWorkspace("creator-library-remove");
        var images = CreateImageService();
        var (studio, _) = CreateStudio(workspace, images);
        var library = new PersonalIconLibraryService(
            new FileSystemPersonalIconLibraryStore(workspace.Paths),
            studio,
            NullLogger<PersonalIconLibraryService>.Instance);
        var draft = await studio.CreateDraftAsync("library-remove");
        Assert.True((await studio.ImportAssetAsync(draft, CategoryId.Study, Asset("bunny.png"))).Success);

        var saved = await library.SaveCurrentAsync(draft, CategoryId.Study, "待移除");
        Assert.True(saved.Success, saved.Error);
        var entry = Assert.IsType<PersonalIconEntry>(saved.Entry);

        var removed = await library.RemoveAsync(entry);
        Assert.True(removed.Success, removed.Error);
        Assert.Empty(await library.ListAsync());
        Assert.True(Directory.Exists(workspace.Paths.RemovedIconLibraryDirectory));
        Assert.Single(Directory.EnumerateDirectories(workspace.Paths.RemovedIconLibraryDirectory));
        Assert.True(File.Exists(studio.ResolveDraftPath(draft, Assert.Single(draft.Categories).Value.ProcessedPngRelativePath)));
    }

    private static void EraseMaskRegion(
        byte[] mask,
        int left,
        int top,
        int right,
        int bottom,
        byte value)
    {
        const int size = CreatorStudioService.BrushCanvasSize;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                mask[(y * size) + x] = value;
            }
        }
    }

    private static (CreatorStudioService Studio, FileSystemCreatorDraftStore Drafts) CreateStudio(
        TestWorkspace workspace,
        CreatorImageService images)
    {
        var drafts = new FileSystemCreatorDraftStore(workspace.Paths);
        var packager = new CreatorThemePackager(workspace.Paths, drafts, images);
        var installer = new SecureZipThemeInstaller(workspace.Paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var studio = new CreatorStudioService(
            images,
            drafts,
            packager,
            installer,
            NullLogger<CreatorStudioService>.Instance);
        return (studio, drafts);
    }

    private static CreatorImageService CreateImageService() =>
        new(new IconQualityAnalyzer(), new ImageNormalizer(), new MultiSizeIcoEncoder());

    private static string Asset(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Creator", name);
}