using Microsoft.Extensions.Logging;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Themes;

/// <summary>
/// 首次运行时把随程序发布的“绒绒小屋”主题复制到持久化主题目录。
/// 目标路径不可变（主题 ID + 版本），升级需发布新版本目录。
/// </summary>
public sealed class BuiltInThemeSeeder
{
    public const string ThemeId = BuiltInThemes.WoollyCottage;
    public const string Version = "1.0.1";

    private readonly AppPaths _paths;
    private readonly ILogger<BuiltInThemeSeeder> _logger;

    public BuiltInThemeSeeder(AppPaths paths, ILogger<BuiltInThemeSeeder> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public Task<string?> EnsureInstalledAsync(
        string sourceDirectory,
        CancellationToken cancellationToken = default)
    {
        var target = Path.Combine(_paths.ThemesDirectory, ThemeId, Version);
        var manifestPath = Path.Combine(target, ThemeManifestFile.FileName);

        if (File.Exists(manifestPath))
        {
            return Task.FromResult<string?>(target);
        }

        if (!Directory.Exists(sourceDirectory))
        {
            _logger.LogWarning("未找到内置主题资源目录：{Source}", sourceDirectory);
            return Task.FromResult<string?>(null);
        }

        var manifest = ThemeManifestFile.TryLoad(sourceDirectory, out var manifestError);
        if (manifest is null)
        {
            _logger.LogError("内置主题清单无效：{Error}", manifestError);
            return Task.FromResult<string?>(null);
        }

        var errors = ThemeValidator.Validate(manifest, sourceDirectory);
        if (errors.Count > 0)
        {
            _logger.LogError("内置主题资源校验失败：{Errors}", string.Join(" ", errors));
            return Task.FromResult<string?>(null);
        }

        if (Directory.Exists(target))
        {
            _logger.LogError("内置主题目标目录已存在但不完整，已停止以免覆盖：{Target}", target);
            return Task.FromResult<string?>(null);
        }

        var staging = Path.Combine(_paths.StagingDirectory, "builtin-" + Guid.NewGuid().ToString("N"));

        try
        {
            _paths.EnsureCreated();
            CopyDirectory(sourceDirectory, staging);

            var stagedManifest = ThemeManifestFile.TryLoad(staging, out var stagedError);
            if (stagedManifest is null)
            {
                _logger.LogError("复制后的内置主题清单无效：{Error}", stagedError);
                return Task.FromResult<string?>(null);
            }

            var stagedErrors = ThemeValidator.Validate(stagedManifest, staging);
            if (stagedErrors.Count > 0)
            {
                _logger.LogError("复制后的内置主题资源校验失败：{Errors}", string.Join(" ", stagedErrors));
                return Task.FromResult<string?>(null);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(staging, target);
            _logger.LogInformation("已安装内置主题 {ThemeId} {Version} → {Target}", ThemeId, Version, target);
            return Task.FromResult<string?>(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "安装内置主题失败。");
            return Task.FromResult<string?>(null);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging) &&
                    Domain.Safety.PathSafety.IsPathWithin(staging, _paths.StagingDirectory))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch (Exception)
            {
                // 暂存目录清理失败不影响已安装主题。
            }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var targetPath = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(file, targetPath, overwrite: false);
        }
    }
}