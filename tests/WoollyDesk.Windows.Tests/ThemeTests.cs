using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Themes;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Infrastructure.Themes;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Windows.Tests;

public sealed class ThemeTests
{
    [Fact]
    public void IcoValidator_AcceptsGeneratedAndRealIcons()
    {
        using var temp = new TemporaryDirectory("ico");
        var generated = Path.Combine(temp.Path, "generated.ico");
        TestIcons.WriteIco(generated, 16, 32, 48, 256);

        var info = IcoValidator.Inspect(generated);

        Assert.True(info.IsValid, info.Error);
        Assert.Equal(new[] { 16, 32, 48, 256 }, info.Sizes);
    }

    [Fact]
    public void IcoValidator_RejectsCorruptFile()
    {
        using var temp = new TemporaryDirectory("ico-bad");
        var corrupt = Path.Combine(temp.Path, "bad.ico");
        TestIcons.WriteCorruptIco(corrupt);

        Assert.False(IcoValidator.Inspect(corrupt).IsValid);
    }

    [Fact]
    public void PngValidator_AcceptsRgbaAndRejectsCorrupt()
    {
        using var temp = new TemporaryDirectory("png");
        var png = Path.Combine(temp.Path, "a.png");
        TestIcons.WritePng(png);

        var info = PngValidator.Inspect(png);
        Assert.True(info.IsValid, info.Error);
        Assert.True(info.HasAlpha);
        Assert.Equal(1, info.Width);

        var corrupt = Path.Combine(temp.Path, "bad.png");
        File.WriteAllBytes(corrupt, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00]);
        Assert.False(PngValidator.Inspect(corrupt).IsValid);
    }

    [Fact]
    public void OfficialWoollyCottagePackage_PassesValidation()
    {
        var repoRoot = RepoLocator.FindRepositoryRoot();
        Assert.NotNull(repoRoot);

        var themeDirectory = Path.Combine(
            repoRoot!,
            "src",
            "WoollyDesk.App",
            "Resources",
            "themes",
            "woolly-cottage");

        Assert.True(Directory.Exists(themeDirectory), themeDirectory);

        var manifest = ThemeManifestFile.TryLoad(themeDirectory, out var manifestError);
        Assert.NotNull(manifest);
        Assert.Equal("woolly-cottage", manifest!.Id);
        Assert.Equal("绒绒小屋", manifest.Name);
        Assert.Equal(10, manifest.Categories.Count);

        var errors = ThemeValidator.Validate(manifest, themeDirectory);
        Assert.True(errors.Count == 0, string.Join("；", errors));

        foreach (var (key, relative) in manifest.Categories)
        {
            var iconPath = Path.Combine(themeDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            var ico = IcoValidator.Inspect(iconPath);
            Assert.True(ico.IsValid, $"{key}: {ico.Error}");
            Assert.Equal(new[] { 16, 24, 32, 48, 64, 128, 256 }, ico.Sizes);
        }

        foreach (var pngPath in Directory.EnumerateFiles(Path.Combine(themeDirectory, "png"), "*.png"))
        {
            var png = PngValidator.Inspect(pngPath);
            Assert.True(png.IsValid, png.Error);
            Assert.True(png.HasAlpha, pngPath);
            Assert.Equal(1024, png.Width);
            Assert.Equal(1024, png.Height);
        }
    }

    [Fact]
    public async Task XiaoShenTheme_SeedsAlongsideWoollyCottage_WithAllIconSizes()
    {
        using var temp = new TemporaryDirectory("built-in-themes");
        var repoRoot = RepoLocator.FindRepositoryRoot();
        Assert.NotNull(repoRoot);
        var resources = Path.Combine(repoRoot!, "src", "WoollyDesk.App", "Resources", "themes");
        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        var seeder = new BuiltInThemeSeeder(paths, NullLogger<BuiltInThemeSeeder>.Instance);
        foreach (var id in BuiltInThemes.Ids)
        {
            var source = Path.Combine(resources, id);
            var installed = await seeder.EnsureInstalledAsync(source, id);
            Assert.NotNull(installed);
            Assert.Equal(installed, await seeder.EnsureInstalledAsync(source, id));
        }

        var repository = new FileSystemThemeRepository(paths);
        var themes = await repository.ListAsync();
        Assert.Equal(2, themes.Count);
        Assert.All(themes, theme => Assert.True(theme.IsBuiltIn));
        var xiaoshen = Assert.Single(themes, theme => theme.ThemeId == BuiltInThemes.XiaoShenBlueWhale);
        Assert.Equal("小深 · 蓝鲸日常", xiaoshen.Name);
        Assert.NotNull(xiaoshen.PreviewLightPath);
        Assert.NotNull(xiaoshen.PreviewDarkPath);
        Assert.Equal(10, xiaoshen.Manifest.Categories.Count);
        foreach (var key in xiaoshen.Manifest.Categories.Keys)
        {
            var path = await repository.GetIconPathAsync(xiaoshen.ThemeId, key);
            Assert.NotNull(path);
            var ico = IcoValidator.Inspect(path);
            Assert.True(ico.IsValid, ico.Error);
            Assert.Equal(new[] { 16, 24, 32, 48, 64, 128, 256 }, ico.Sizes);

            var png = PngValidator.Inspect(Path.Combine(xiaoshen.InstallPath, "png", $"folder_{key}.png"));
            Assert.True(png.IsValid && png.HasAlpha, png.Error);
        }
    }

    [Fact]
    public void ThemeValidator_RejectsEscapingCategoryPath()
    {
        using var temp = new TemporaryDirectory("theme-escape");
        var root = temp.CreateDirectory("theme");
        Directory.CreateDirectory(Path.Combine(root, "icons"));
        TestIcons.WriteIco(Path.Combine(root, "icons", "folder_study.ico"));
        TestIcons.WriteIco(Path.Combine(temp.Path, "outside.ico"));

        var manifest = new ThemeManifest
        {
            Id = "escape-theme",
            Name = "越界主题",
            Version = "1.0.0",
            Categories = new Dictionary<string, string> { ["study"] = "../outside.ico" },
        };

        var errors = ThemeValidator.Validate(manifest, root);

        Assert.Contains(errors, e => e.Contains("越界") || e.Contains("不安全"));
    }

    [Fact]
    public async Task Installer_ImportsValidZipTheme()
    {
        using var temp = new TemporaryDirectory("theme-import");
        var zip = BuildThemeZip(temp, "test-theme", "1.0.0", includePreview: true);
        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        paths.EnsureCreated();
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);

        var result = await installer.ImportFromZipAsync(zip);

        Assert.True(result.Success, result.Error);
        Assert.NotNull(result.Theme);
        Assert.Equal("test-theme", result.Theme!.ThemeId);
        Assert.True(File.Exists(Path.Combine(paths.ThemesDirectory, "test-theme", "1.0.0", "theme.json")));

        var repository = new FileSystemThemeRepository(paths);
        var themes = await repository.ListAsync();
        Assert.Single(themes);
        Assert.Equal("测试主题", themes[0].Name);

        var iconPath = await repository.GetIconPathAsync("test-theme", "study");
        Assert.NotNull(iconPath);
        Assert.True(File.Exists(iconPath));

        Assert.Empty(Directory.EnumerateDirectories(paths.StagingDirectory));
    }

    [Fact]
    public async Task Installer_CancelDuringExtraction_CleansStagingAndCanRetry()
    {
        using var temp = new TemporaryDirectory("theme-cancel");
        using var cancellation = new CancellationTokenSource();
        var zip = BuildThemeZip(temp, "cancel-theme", "1.0.0", includePreview: true);
        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);
        var progress = new CancelAfterFirstEntry(cancellation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => installer.ImportFromZipAsync(zip, cancellation.Token, progress));
        Assert.Empty(Directory.EnumerateDirectories(paths.StagingDirectory));
        Assert.Empty(Directory.EnumerateDirectories(paths.ThemesDirectory));
        Assert.True((await installer.ImportFromZipAsync(zip)).Success);
    }

    private sealed class CancelAfterFirstEntry(CancellationTokenSource cancellation) : IProgress<ThemeImportProgress>
    {
        public void Report(ThemeImportProgress value)
        {
            if (value.CompletedEntries == 1)
            {
                cancellation.Cancel();
            }
        }
    }

    [Fact]
    public async Task Installer_RejectsDuplicateVersion()
    {
        using var temp = new TemporaryDirectory("theme-dup");
        var zip = BuildThemeZip(temp, "dup-theme", "1.0.0");
        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        paths.EnsureCreated();
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);

        var first = await installer.ImportFromZipAsync(zip);
        Assert.True(first.Success, first.Error);

        var second = await installer.ImportFromZipAsync(zip);

        Assert.False(second.Success);
        Assert.Contains("已安装", second.Error);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("icons/../../evil.txt")]
    public async Task Installer_RejectsPathTraversalEntries(string entryName)
    {
        using var temp = new TemporaryDirectory("theme-zip-evil");
        var zip = Path.Combine(temp.Path, "evil.zip");

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry(entryName);
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("evil");
        }

        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        paths.EnsureCreated();
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);

        var result = await installer.ImportFromZipAsync(zip);

        Assert.False(result.Success);
        Assert.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(paths.Root, "evil.txt")));
    }

    [Fact]
    public async Task Installer_AdaptsLegacyIconManifestPackage()
    {
        using var temp = new TemporaryDirectory("theme-legacy");
        var source = temp.CreateDirectory("legacy-src");
        Directory.CreateDirectory(Path.Combine(source, "ICO"));
        TestIcons.WriteIco(Path.Combine(source, "ICO", "folder_study.ico"));
        File.WriteAllText(
            Path.Combine(source, "icon_manifest.json"),
            """
            [
              { "category": "学习 / 课程", "png": "PNG/folder_study.png", "ico": "ICO/folder_study.ico", "sizes": [16,32,48,256] }
            ]
            """);

        var zip = Path.Combine(temp.Path, "legacy-pack.zip");
        ZipFile.CreateFromDirectory(source, zip);

        var paths = new AppPaths(Path.Combine(temp.Path, "data"));
        paths.EnsureCreated();
        var installer = new SecureZipThemeInstaller(paths, NullLogger<SecureZipThemeInstaller>.Instance);

        var result = await installer.ImportFromZipAsync(zip);

        Assert.True(result.Success, result.Error);
        Assert.Equal("legacy-pack", result.Theme!.ThemeId);

        var manifest = ThemeManifestFile.TryLoad(result.Theme.InstallPath, out var error);
        Assert.NotNull(manifest);
        Assert.True(manifest!.Categories.ContainsKey("study"), error);
    }

    private static string BuildThemeZip(
        TemporaryDirectory temp,
        string themeId,
        string version,
        bool includePreview = false)
    {
        var source = temp.CreateDirectory("theme-src-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(source, "icons"));
        TestIcons.WriteIco(Path.Combine(source, "icons", "folder_study.ico"));

        var manifest = new ThemeManifest
        {
            SchemaVersion = "1.0",
            Id = themeId,
            Name = "测试主题",
            Version = version,
            Author = "tests",
            Categories = new Dictionary<string, string>
            {
                ["study"] = "icons/folder_study.ico",
            },
        };

        if (includePreview)
        {
            Directory.CreateDirectory(Path.Combine(source, "previews"));
            TestIcons.WritePng(Path.Combine(source, "previews", "light.png"));
            manifest.PreviewLight = "previews/light.png";
        }

        ThemeManifestFile.Save(source, manifest);

        var zip = Path.Combine(temp.Path, $"theme-{Guid.NewGuid():N}.zip");
        ZipFile.CreateFromDirectory(source, zip);
        return zip;
    }
}

internal static class RepoLocator
{
    public static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "WoollyDesk.sln")) ||
                File.Exists(Path.Combine(directory.FullName, "WoollyDesk.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }
}