using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Safety;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Themes;

/// <summary>
/// 主题 ZIP 导入器：路径穿越、绝对路径、ADS、符号链接、超大解压、
/// 非法图标与越界资源一律整包拒绝。解压仅发生在应用私有暂存目录。
/// </summary>
public sealed class SecureZipThemeInstaller : IThemeInstaller
{
    public const long MaxZipBytes = 200L * 1024 * 1024;
    public const long MaxEntryBytes = 32L * 1024 * 1024;
    public const long MaxTotalUncompressedBytes = 512L * 1024 * 1024;
    public const int MaxEntries = 2000;

    private readonly AppPaths _paths;
    private readonly ILogger<SecureZipThemeInstaller> _logger;

    public SecureZipThemeInstaller(AppPaths paths, ILogger<SecureZipThemeInstaller> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<ThemeImportResult> ImportFromZipAsync(
        string zipPath,
        CancellationToken cancellationToken = default,
        IProgress<ThemeImportProgress>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new("正在检查压缩包…"));
        if (!PathSafety.IsLocalAbsolutePath(zipPath) ||
            !string.Equals(Path.GetExtension(zipPath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            return new ThemeImportResult(false, null, "请选择本地 .zip 主题包。");
        }

        try
        {
            var fileInfo = new FileInfo(zipPath);
            if (!fileInfo.Exists)
            {
                return new ThemeImportResult(false, null, "主题包不存在。");
            }

            if (fileInfo.Length > MaxZipBytes)
            {
                return new ThemeImportResult(false, null, "主题包体积超过限制。");
            }

            _paths.EnsureCreated();
            var staging = Path.Combine(_paths.StagingDirectory, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

            try
            {
                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    var archiveError = ValidateArchive(archive, cancellationToken);
                    if (archiveError is not null)
                    {
                        return new ThemeImportResult(false, null, archiveError);
                    }

                    var completed = 0;
                    var total = archive.Entries.Count;
                    progress?.Report(new("正在解压…", completed, total));
                    foreach (var entry in archive.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!ExtractEntry(entry, staging, cancellationToken, out var extractionError))
                        {
                            return new ThemeImportResult(false, null, extractionError);
                        }

                        progress?.Report(new("正在解压…", ++completed, total));
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new("正在校验主题资源…"));
                var root = FindThemeRoot(staging, zipPath, out var rootError);
                if (root is null)
                {
                    return new ThemeImportResult(false, null, rootError);
                }

                var manifest = ThemeManifestFile.TryLoad(root, out var manifestError);
                if (manifest is null)
                {
                    return new ThemeImportResult(false, null, manifestError ?? "theme.json 无法读取。");
                }

                var errors = ThemeValidator.Validate(manifest, root);
                if (errors.Count > 0)
                {
                    return new ThemeImportResult(false, null, string.Join(" ", errors));
                }

                var target = Path.Combine(_paths.ThemesDirectory, manifest.Id, manifest.Version);
                if (Directory.Exists(target))
                {
                    return new ThemeImportResult(false, null, "该主题版本已安装。请提升版本号后再导入。");
                }

                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(root, target);

                _logger.LogInformation("已导入主题 {ThemeId} {Version} → {Target}", manifest.Id, manifest.Version, target);
                return new ThemeImportResult(true, FileSystemThemeRepository.Build(manifest, target), null);
            }
            finally
            {
                CleanupStaging(staging);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "导入主题失败：{Zip}", zipPath);
            return new ThemeImportResult(false, null, "导入失败：" + ex.Message);
        }
    }

    private static string? ValidateArchive(ZipArchive archive, CancellationToken cancellationToken)
    {
        if (archive.Entries.Count == 0)
        {
            return "主题包为空。";
        }

        if (archive.Entries.Count > MaxEntries)
        {
            return "主题包文件数量超过限制。";
        }

        long total = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.FullName.IndexOf('\0') >= 0 || !PathSafety.IsSafeZipEntryName(entry.FullName))
            {
                return $"主题包包含不安全路径：{entry.FullName}";
            }

            if (IsSymbolicLink(entry))
            {
                return $"主题包包含符号链接：{entry.FullName}";
            }

            if (entry.Length > MaxEntryBytes)
            {
                return $"文件过大：{entry.FullName}";
            }

            total += entry.Length;
            if (total > MaxTotalUncompressedBytes)
            {
                return "主题包解压后体积超过限制。";
            }
        }

        return null;
    }

    private static bool ExtractEntry(ZipArchiveEntry entry, string staging, CancellationToken cancellationToken, out string? error)
    {
        error = null;
        var relative = PathSafety.ToSafeRelativePath(entry.FullName);
        if (relative is null)
        {
            error = $"不安全的压缩包条目：{entry.FullName}";
            return false;
        }

        var destination = Path.GetFullPath(Path.Combine(staging, relative));
        if (!PathSafety.IsPathWithin(destination, staging))
        {
            error = $"压缩包条目越界：{entry.FullName}";
            return false;
        }

        if (entry.Name.Length == 0)
        {
            Directory.CreateDirectory(destination);
            return true;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        try
        {
            using var source = entry.Open();
            using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long written = 0;

            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                written += read;
                if (written > MaxEntryBytes)
                {
                    error = $"文件解压后超过限制：{entry.FullName}";
                    return false;
                }

                target.Write(buffer, 0, read);
            }

            return true;
        }
        catch (IOException ex)
        {
            error = $"解压失败：{entry.FullName}（{ex.Message}）";
            return false;
        }
    }

    private static bool IsSymbolicLink(ZipArchiveEntry entry)
    {
        var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
        return unixMode == 0xA000;
    }

    private static string? FindThemeRoot(string staging, string zipPath, out string? error)
    {
        error = null;

        if (File.Exists(Path.Combine(staging, ThemeManifestFile.FileName)))
        {
            return staging;
        }

        var manifests = Directory.EnumerateFiles(staging, ThemeManifestFile.FileName, SearchOption.AllDirectories).ToList();
        if (manifests.Count == 1)
        {
            return Path.GetDirectoryName(manifests[0]);
        }

        if (manifests.Count > 1)
        {
            error = "主题包包含多个 theme.json，无法确定入口。";
            return null;
        }

        // 兼容资源包原始结构：icon_manifest.json 数组。
        var legacyRoots = Directory
            .EnumerateFiles(staging, LegacyIconManifestAdapter.FileName, SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName)
            .Where(static d => d is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var fallbackName = Path.GetFileNameWithoutExtension(zipPath);

        foreach (var legacyRoot in legacyRoots)
        {
            var manifest = LegacyIconManifestAdapter.TryCreate(legacyRoot!, fallbackName);
            if (manifest is null)
            {
                continue;
            }

            ThemeManifestFile.Save(legacyRoot!, manifest);
            return legacyRoot;
        }

        error = "未找到 theme.json 或可识别的 icon_manifest.json。";
        return null;
    }

    private void CleanupStaging(string staging)
    {
        try
        {
            if (!Directory.Exists(staging) || !PathSafety.IsPathWithin(staging, _paths.StagingDirectory))
            {
                return;
            }

            Directory.Delete(staging, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "清理导入暂存目录失败：{Staging}", staging);
        }
    }
}