using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// SQLite 连接与最小 schema。数据库只保存可重建的索引数据；
/// 原始状态快照与事务日志均独立存放。
/// </summary>
public sealed class SqliteWoollyDatabase
{
    private const int SchemaVersion = 1;

    private readonly string _connectionString;
    private readonly object _gate = new();
    private readonly ILogger<SqliteWoollyDatabase> _logger;
    private bool _schemaReady;

    public SqliteWoollyDatabase(AppPaths paths, ILogger<SqliteWoollyDatabase> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _logger = logger;
        Directory.CreateDirectory(paths.DataDirectory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = paths.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        EnsureSchema(connection);
        return connection;
    }

    public bool TryOpen(out SqliteConnection? connection, out string? error)
    {
        try
        {
            connection = Open();
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "SQLite 不可用，将仅使用独立事务日志与快照。");
            connection = null;
            error = ex.Message;
            return false;
        }
    }

    private void EnsureSchema(SqliteConnection connection)
    {
        lock (_gate)
        {
            if (_schemaReady)
            {
                return;
            }

            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode=WAL;

                CREATE TABLE IF NOT EXISTS schema_meta (
                    key   TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS icon_transactions (
                    id          TEXT PRIMARY KEY,
                    kind        INTEGER NOT NULL,
                    state       INTEGER NOT NULL,
                    created_utc TEXT NOT NULL,
                    updated_utc TEXT NOT NULL,
                    note        TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS icon_transaction_items (
                    transaction_id    TEXT NOT NULL,
                    folder_path       TEXT NOT NULL,
                    expected_identity TEXT NULL,
                    snapshot_id       TEXT NULL,
                    target_snapshot_id TEXT NULL,
                    target_icon_path  TEXT NULL,
                    target_icon_index INTEGER NOT NULL DEFAULT 0,
                    state             INTEGER NOT NULL,
                    error             TEXT NULL,
                    PRIMARY KEY (transaction_id, folder_path)
                );

                CREATE INDEX IF NOT EXISTS ix_items_folder ON icon_transaction_items(folder_path);

                CREATE TABLE IF NOT EXISTS folders (
                    folder_id      TEXT PRIMARY KEY,
                    path           TEXT NOT NULL UNIQUE,
                    name           TEXT NOT NULL,
                    identity       TEXT NULL,
                    last_scan_utc  TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS folder_category_mappings (
                    folder_id   TEXT PRIMARY KEY,
                    category_id TEXT NOT NULL,
                    source      TEXT NOT NULL,
                    confirmed   INTEGER NOT NULL DEFAULT 0,
                    updated_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS themes (
                    theme_id      TEXT PRIMARY KEY,
                    name          TEXT NOT NULL,
                    version       TEXT NOT NULL,
                    author        TEXT NULL,
                    install_path  TEXT NOT NULL,
                    installed_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS theme_icons (
                    theme_id    TEXT NOT NULL,
                    category_id TEXT NOT NULL,
                    icon_path   TEXT NOT NULL,
                    PRIMARY KEY (theme_id, category_id)
                );

                CREATE TABLE IF NOT EXISTS ai_provider_configs (
                    provider_id TEXT PRIMARY KEY,
                    enabled     INTEGER NOT NULL DEFAULT 0,
                    base_url    TEXT NULL,
                    model       TEXT NULL,
                    timeout_seconds INTEGER NOT NULL DEFAULT 30,
                    max_concurrency INTEGER NOT NULL DEFAULT 1,
                    credential_target TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS season_rules (
                    season_id  TEXT PRIMARY KEY,
                    start_month INTEGER NOT NULL,
                    start_day   INTEGER NOT NULL,
                    end_month   INTEGER NOT NULL,
                    end_day     INTEGER NOT NULL,
                    theme_id    TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS app_settings (
                    key   TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                """;

            command.ExecuteNonQuery();

            using var meta = connection.CreateCommand();
            meta.CommandText = """
                INSERT INTO schema_meta(key, value) VALUES ('schema_version', $version)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """;
            meta.Parameters.AddWithValue("$version", SchemaVersion.ToString());
            meta.ExecuteNonQuery();

            _schemaReady = true;
        }
    }
}