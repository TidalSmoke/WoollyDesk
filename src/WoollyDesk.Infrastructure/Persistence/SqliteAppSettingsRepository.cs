using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// 应用设置：SQLite 持久化，数据库不可用时退化为进程内设置，不阻断任何安全流程。
/// </summary>
public sealed class SqliteAppSettingsRepository : IAppSettingsRepository
{
    private readonly SqliteWoollyDatabase _database;
    private readonly ILogger<SqliteAppSettingsRepository> _logger;
    private readonly ConcurrentDictionary<string, string> _fallback = new(StringComparer.Ordinal);

    public SqliteAppSettingsRepository(
        SqliteWoollyDatabase database,
        ILogger<SqliteAppSettingsRepository> logger)
    {
        _database = database;
        _logger = logger;
    }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.FromResult(_fallback.TryGetValue(key, out var fallback) ? fallback : null);
        }

        try
        {
            using (connection)
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT value FROM app_settings WHERE key = $key;";
                command.Parameters.AddWithValue("$key", key);
                return Task.FromResult(command.ExecuteScalar() as string);
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "读取设置失败：{Key}", key);
            return Task.FromResult<string?>(null);
        }
    }

    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _fallback[key] = value;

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
                    INSERT INTO app_settings(key, value) VALUES ($key, $value)
                    ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                    """;
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$value", value);
                command.ExecuteNonQuery();
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "写入设置失败：{Key}", key);
        }

        return Task.CompletedTask;
    }
}