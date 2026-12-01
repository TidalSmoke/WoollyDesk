using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// 快照存储：JSON 元数据 + 独立 .bin 原始字节。
/// 完全独立于 SQLite，数据库损坏不会丢失恢复能力。
/// </summary>
public sealed partial class FileSystemIconSnapshotStore : IIconSnapshotStore
{
    private readonly AppPaths _paths;
    private readonly ILogger<FileSystemIconSnapshotStore> _logger;

    public FileSystemIconSnapshotStore(AppPaths paths, ILogger<FileSystemIconSnapshotStore> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public Task SaveAsync(IconSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsValidSnapshotId(snapshot.SnapshotId))
        {
            throw new ArgumentException("快照 ID 格式非法。", nameof(snapshot));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_paths.SnapshotDirectory);

        var basePath = Path.Combine(_paths.SnapshotDirectory, snapshot.SnapshotId);
        var binaryName = snapshot.SnapshotId + ".bin";
        var binaryPath = Path.Combine(_paths.SnapshotDirectory, binaryName);

        if (snapshot.OriginalDesktopIniBytes is { Length: > 0 })
        {
            AtomicFile.WriteAllBytes(binaryPath, snapshot.OriginalDesktopIniBytes);
        }
        else if (File.Exists(binaryPath))
        {
            File.Delete(binaryPath);
        }

        var dto = new SnapshotDto
        {
            SnapshotId = snapshot.SnapshotId,
            FolderPath = snapshot.FolderPath,
            Identity = snapshot.Identity,
            DesktopIniExisted = snapshot.DesktopIniExisted,
            OriginalDesktopIniHash = snapshot.OriginalDesktopIniHash,
            OriginalDesktopIniFile = snapshot.OriginalDesktopIniBytes is { Length: > 0 } ? binaryName : null,
            DesktopIniAttributes = (int)snapshot.DesktopIniAttributes,
            FolderAttributes = (int)snapshot.FolderAttributes,
            OriginalIconPath = snapshot.OriginalIconPath,
            OriginalIconIndex = snapshot.OriginalIconIndex,
            PlannedDesktopIniHash = snapshot.PlannedDesktopIniHash,
            PlannedRemoveDesktopIni = snapshot.PlannedRemoveDesktopIni,
            CapturedUtc = snapshot.CapturedAtUtc,
        };

        var json = JsonSerializer.Serialize(dto, WoollyJson.Journal);
        AtomicFile.WriteAllText(basePath + ".json", json);
        _logger.LogDebug("已保存快照 {SnapshotId}（{Folder}）", snapshot.SnapshotId, snapshot.FolderPath);

        return Task.CompletedTask;
    }

    public Task<IconSnapshot?> GetAsync(string snapshotId, CancellationToken cancellationToken = default)
    {
        if (!IsValidSnapshotId(snapshotId))
        {
            return Task.FromResult<IconSnapshot?>(null);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var basePath = Path.Combine(_paths.SnapshotDirectory, snapshotId);
        var jsonPath = basePath + ".json";
        if (!File.Exists(jsonPath))
        {
            return Task.FromResult<IconSnapshot?>(null);
        }

        try
        {
            var dto = JsonSerializer.Deserialize<SnapshotDto>(File.ReadAllBytes(jsonPath), WoollyJson.Journal);
            if (dto is null || dto.SnapshotId != snapshotId)
            {
                return Task.FromResult<IconSnapshot?>(null);
            }

            byte[]? bytes = null;
            if (!string.IsNullOrWhiteSpace(dto.OriginalDesktopIniFile))
            {
                var binaryPath = Path.Combine(_paths.SnapshotDirectory, Path.GetFileName(dto.OriginalDesktopIniFile));
                if (File.Exists(binaryPath))
                {
                    bytes = File.ReadAllBytes(binaryPath);
                }
                else
                {
                    _logger.LogWarning("快照 {SnapshotId} 的原始字节缺失，恢复将被拒绝。", snapshotId);
                }
            }

            var snapshot = new IconSnapshot
            {
                SnapshotId = dto.SnapshotId,
                FolderPath = dto.FolderPath,
                Identity = dto.Identity,
                DesktopIniExisted = dto.DesktopIniExisted,
                OriginalDesktopIniBytes = bytes,
                OriginalDesktopIniHash = dto.OriginalDesktopIniHash,
                DesktopIniAttributes = (FileAttributes)dto.DesktopIniAttributes,
                FolderAttributes = (FileAttributes)dto.FolderAttributes,
                OriginalIconPath = dto.OriginalIconPath,
                OriginalIconIndex = dto.OriginalIconIndex,
                PlannedDesktopIniHash = dto.PlannedDesktopIniHash,
                PlannedRemoveDesktopIni = dto.PlannedRemoveDesktopIni,
                CapturedAtUtc = dto.CapturedUtc,
            };

            return Task.FromResult<IconSnapshot?>(snapshot);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "读取快照 {SnapshotId} 失败。", snapshotId);
            return Task.FromResult<IconSnapshot?>(null);
        }
    }

    public static bool IsValidSnapshotId(string? snapshotId) =>
        snapshotId is not null && SnapshotIdPattern().IsMatch(snapshotId);

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex SnapshotIdPattern();

    private sealed class SnapshotDto
    {
        public string SnapshotId { get; set; } = string.Empty;

        public string FolderPath { get; set; } = string.Empty;

        public FolderIdentity Identity { get; set; }

        public bool DesktopIniExisted { get; set; }

        public string? OriginalDesktopIniHash { get; set; }

        public string? OriginalDesktopIniFile { get; set; }

        public int DesktopIniAttributes { get; set; }

        public int FolderAttributes { get; set; }

        public string? OriginalIconPath { get; set; }

        public int? OriginalIconIndex { get; set; }

        public string? PlannedDesktopIniHash { get; set; }

        public bool PlannedRemoveDesktopIni { get; set; }

        public DateTimeOffset CapturedUtc { get; set; }
    }
}