using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// 桌面文件夹与分类映射的 SQLite 存储。数据库不可用时降级为本次会话可用，
/// 不影响图标安全引擎与用户文件。
/// </summary>
public sealed class SqliteFolderMetadataRepository : IFolderMetadataRepository
{
    private readonly SqliteWoollyDatabase _database;
    private readonly ILogger<SqliteFolderMetadataRepository> _logger;

    public SqliteFolderMetadataRepository(
        SqliteWoollyDatabase database,
        ILogger<SqliteFolderMetadataRepository> logger)
    {
        _database = database;
        _logger = logger;
    }

    public Task<string> UpsertAsync(
        DesktopFolder folder,
        DateTimeOffset scannedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        cancellationToken.ThrowIfCancellationRequested();

        var path = NormalizePath(folder.FullPath);
        var fallbackId = "mem-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..16];

        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.FromResult(fallbackId);
        }

        try
        {
            using (connection)
            {
                var existingId = FindFolderId(connection, path);
                var folderId = existingId ?? Guid.NewGuid().ToString("N");

                using var command = connection.CreateCommand();
                command.CommandText = existingId is null
                    ? """
                      INSERT INTO folders(folder_id, path, name, identity, last_scan_utc)
                      VALUES ($id, $path, $name, $identity, $scan);
                      """
                    : """
                      UPDATE folders
                      SET name = $name, identity = $identity, last_scan_utc = $scan
                      WHERE folder_id = $id;
                      """;
                command.Parameters.AddWithValue("$id", folderId);
                command.Parameters.AddWithValue("$path", path);
                command.Parameters.AddWithValue("$name", folder.Name);
                command.Parameters.AddWithValue(
                    "$identity",
                    folder.Identity?.ToString() ?? (object)DBNull.Value);
                command.Parameters.AddWithValue(
                    "$scan",
                    scannedAtUtc.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();

                return Task.FromResult(folderId);
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "文件夹记录写入失败，本次会话使用内存标识：{Path}", path);
            return Task.FromResult(fallbackId);
        }
    }

    public Task SetCategoryAsync(
        string folderId,
        CategoryId category,
        CategoryAssignmentSource source,
        bool confirmed,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderId))
        {
            return Task.CompletedTask;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            using (connection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO folder_category_mappings(folder_id, category_id, source, confirmed, updated_utc)
                    VALUES ($folder, $category, $source, $confirmed, $updated)
                    ON CONFLICT(folder_id) DO UPDATE SET
                        category_id = excluded.category_id,
                        source = excluded.source,
                        confirmed = excluded.confirmed,
                        updated_utc = excluded.updated_utc;
                    """;
                command.Parameters.AddWithValue("$folder", folderId);
                command.Parameters.AddWithValue("$category", CategoryCatalog.ToKey(category));
                command.Parameters.AddWithValue("$source", source.ToString());
                command.Parameters.AddWithValue("$confirmed", confirmed ? 1 : 0);
                command.Parameters.AddWithValue(
                    "$updated",
                    DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "分类映射写入失败：{FolderId}", folderId);
        }

        return Task.CompletedTask;
    }

    public Task ClearCategoryAsync(string folderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_database.TryOpen(out var connection, out var error) || connection is null)
        {
            throw new InvalidOperationException("分类数据库不可用，无法清除分类：" + error);
        }

        using (connection)
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM folder_category_mappings WHERE folder_id = $folder;";
            command.Parameters.AddWithValue("$folder", folderId);
            command.ExecuteNonQuery();
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, FolderCategoryMapping>> GetCategoryMappingsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new Dictionary<string, FolderCategoryMapping>(StringComparer.OrdinalIgnoreCase);

        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.FromResult<IReadOnlyDictionary<string, FolderCategoryMapping>>(result);
        }

        try
        {
            using (connection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT folder_id, category_id, source, confirmed, updated_utc
                    FROM folder_category_mappings;
                    """;

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var folderId = reader.GetString(0);
                    var categoryText = reader.GetString(1);
                    if (!CategoryCatalog.TryParse(categoryText, out var category))
                    {
                        continue;
                    }

                    var source = Enum.TryParse<CategoryAssignmentSource>(reader.GetString(2), out var parsed)
                        ? parsed
                        : CategoryAssignmentSource.Manual;
                    var updated = DateTimeOffset.TryParse(
                        reader.GetString(4),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind,
                        out var parsedUpdated)
                        ? parsedUpdated
                        : DateTimeOffset.MinValue;

                    result[folderId] = new FolderCategoryMapping(
                        folderId,
                        category,
                        source,
                        reader.GetInt32(3) != 0,
                        updated);
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "分类映射读取失败，本次会话按未匹配处理。");
        }

        return Task.FromResult<IReadOnlyDictionary<string, FolderCategoryMapping>>(result);
    }

    public Task<IReadOnlyList<FolderRecord>> GetRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        limit = Math.Clamp(limit, 1, 500);

        var result = new List<FolderRecord>();
        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.FromResult<IReadOnlyList<FolderRecord>>(result);
        }

        try
        {
            using (connection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT folder_id, path, name, identity, last_scan_utc
                    FROM folders
                    ORDER BY last_scan_utc DESC
                    LIMIT $limit;
                    """;
                command.Parameters.AddWithValue("$limit", limit);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    FolderIdentity? identity = null;
                    if (!reader.IsDBNull(3) && FolderIdentity.TryParse(reader.GetString(3), out var parsed))
                    {
                        identity = parsed;
                    }

                    result.Add(new FolderRecord(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        identity,
                        ParseDate(reader.GetString(4))));
                }
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "文件夹记录读取失败。");
        }

        return Task.FromResult<IReadOnlyList<FolderRecord>>(result);
    }

    private static string? FindFolderId(SqliteConnection connection, string path)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT folder_id FROM folders WHERE path = $path LIMIT 1;";
        command.Parameters.AddWithValue("$path", path);
        return command.ExecuteScalar() as string;
    }

    private static DateTimeOffset ParseDate(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : DateTimeOffset.MinValue;

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}