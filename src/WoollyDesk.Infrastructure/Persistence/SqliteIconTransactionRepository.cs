using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// 事务仓储：独立日志文件为权威来源，SQLite 为可查询镜像。
/// 数据库损坏时所有读写会自动降级到日志，不影响图标恢复能力。
/// </summary>
public sealed class SqliteIconTransactionRepository : IIconTransactionRepository
{
    private readonly SqliteWoollyDatabase _database;
    private readonly IconTransactionJournal _journal;
    private readonly ILogger<SqliteIconTransactionRepository> _logger;

    public SqliteIconTransactionRepository(
        SqliteWoollyDatabase database,
        IconTransactionJournal journal,
        ILogger<SqliteIconTransactionRepository> logger)
    {
        _database = database;
        _journal = journal;
        _logger = logger;
    }

    public async Task CreateAsync(IconTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        // 日志写入失败必须抛出：调用方据此在修改真实文件前安全终止。
        await _journal.WriteAsync(transaction, cancellationToken);
        await PersistToDatabaseAsync(transaction, cancellationToken);
    }

    public async Task UpdateAsync(IconTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        await _journal.WriteAsync(transaction, cancellationToken);
        await PersistToDatabaseAsync(transaction, cancellationToken);
    }

    public Task UpdateItemAsync(TransactionItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            using (connection)
            {
                UpsertItem(connection, item);
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "更新事务条目失败：{Folder}", item.FolderPath);
        }

        return Task.CompletedTask;
    }

    public async Task<IconTransaction?> GetAsync(Guid transactionId, CancellationToken cancellationToken = default)
    {
        if (_database.TryOpen(out var connection, out _) && connection is not null)
        {
            try
            {
                using (connection)
                {
                    var transaction = ReadTransactionById(connection, transactionId);
                    if (transaction is not null)
                    {
                        return transaction;
                    }
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "从数据库读取事务失败，改用日志。");
            }
        }

        return _journal.Read(transactionId);
    }

    public Task<IReadOnlyList<IconTransaction>> GetRecoverableAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var map = new Dictionary<Guid, IconTransaction>();
        foreach (var transaction in _journal.ReadAll().Where(static t => t.NeedsRecovery))
        {
            map[transaction.Id] = transaction;
        }

        if (_database.TryOpen(out var connection, out _) && connection is not null)
        {
            try
            {
                using (connection)
                {
                    foreach (var transaction in ReadTransactions(connection, "state IN (0,1,3,5)", 200))
                    {
                        map.TryAdd(transaction.Id, transaction);
                    }
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "数据库不可读，仅使用独立事务日志进行恢复。");
            }
        }

        IReadOnlyList<IconTransaction> result = map.Values.OrderBy(static t => t.CreatedUtc).ToList();
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<IconTransaction>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        limit = Math.Clamp(limit, 1, 500);

        if (_database.TryOpen(out var connection, out _) && connection is not null)
        {
            try
            {
                using (connection)
                {
                    return Task.FromResult(ReadTransactions(connection, null, limit));
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "数据库不可读，历史记录改用事务日志。");
            }
        }

        IReadOnlyList<IconTransaction> fallback = _journal.ReadAll()
            .OrderByDescending(static t => t.CreatedUtc)
            .Take(limit)
            .ToList();

        return Task.FromResult(fallback);
    }

    public Task<IReadOnlyList<IconTransaction>> GetByFolderAsync(
        string folderPath,
        int limit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        limit = Math.Clamp(limit, 1, 200);

        if (_database.TryOpen(out var connection, out _) && connection is not null)
        {
            try
            {
                using (connection)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = """
                        SELECT DISTINCT t.id, t.kind, t.state, t.created_utc, t.updated_utc, t.note
                        FROM icon_transactions t
                        JOIN icon_transaction_items i ON i.transaction_id = t.id
                        WHERE i.folder_path = $path
                        ORDER BY t.created_utc DESC
                        LIMIT $limit;
                        """;
                    command.Parameters.AddWithValue("$path", folderPath);
                    command.Parameters.AddWithValue("$limit", limit);

                    var result = new List<IconTransaction>();
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        result.Add(ReadTransaction(reader));
                    }

                    return Task.FromResult<IReadOnlyList<IconTransaction>>(result);
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "按文件夹查询事务失败，改用日志。");
            }
        }

        IReadOnlyList<IconTransaction> fallback = _journal.ReadAll()
            .Where(t => t.Items.Any(i => string.Equals(i.FolderPath, folderPath, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(static t => t.CreatedUtc)
            .Take(limit)
            .ToList();

        return Task.FromResult(fallback);
    }

    private async Task PersistToDatabaseAsync(IconTransaction transaction, CancellationToken cancellationToken)
    {
        if (!_database.TryOpen(out var connection, out _) || connection is null)
        {
            return;
        }

        try
        {
            using (connection)
            using (var sqliteTransaction = connection.BeginTransaction())
            {
                cancellationToken.ThrowIfCancellationRequested();

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = sqliteTransaction;
                    command.CommandText = """
                        INSERT INTO icon_transactions(id, kind, state, created_utc, updated_utc, note)
                        VALUES ($id, $kind, $state, $created, $updated, $note)
                        ON CONFLICT(id) DO UPDATE SET
                            kind = excluded.kind,
                            state = excluded.state,
                            updated_utc = excluded.updated_utc,
                            note = excluded.note;
                        """;
                    command.Parameters.AddWithValue("$id", transaction.Id.ToString("N"));
                    command.Parameters.AddWithValue("$kind", (int)transaction.Kind);
                    command.Parameters.AddWithValue("$state", (int)transaction.State);
                    command.Parameters.AddWithValue("$created", transaction.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("$updated", transaction.UpdatedUtc.ToString("O", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("$note", (object?)transaction.Note ?? DBNull.Value);
                    command.ExecuteNonQuery();
                }

                foreach (var item in transaction.Items)
                {
                    item.TransactionId = transaction.Id;
                    UpsertItem(connection, item, sqliteTransaction);
                }

                sqliteTransaction.Commit();
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "事务 {TransactionId} 未能写入 SQLite 镜像，独立日志仍有效。", transaction.Id);
        }
    }

    private static void UpsertItem(
        SqliteConnection connection,
        TransactionItem item,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO icon_transaction_items(
                transaction_id, folder_path, expected_identity, snapshot_id, target_snapshot_id,
                target_icon_path, target_icon_index, state, error)
            VALUES ($tx, $folder, $identity, $snapshot, $target, $icon, $index, $state, $error)
            ON CONFLICT(transaction_id, folder_path) DO UPDATE SET
                expected_identity = excluded.expected_identity,
                snapshot_id = excluded.snapshot_id,
                target_snapshot_id = excluded.target_snapshot_id,
                target_icon_path = excluded.target_icon_path,
                target_icon_index = excluded.target_icon_index,
                state = excluded.state,
                error = excluded.error;
            """;
        command.Parameters.AddWithValue("$tx", item.TransactionId.ToString("N"));
        command.Parameters.AddWithValue("$folder", item.FolderPath);
        command.Parameters.AddWithValue("$identity", item.ExpectedIdentity?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$snapshot", (object?)item.SnapshotId ?? DBNull.Value);
        command.Parameters.AddWithValue("$target", (object?)item.TargetSnapshotId ?? DBNull.Value);
        command.Parameters.AddWithValue("$icon", (object?)item.TargetIconPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$index", item.TargetIconIndex);
        command.Parameters.AddWithValue("$state", (int)item.State);
        command.Parameters.AddWithValue("$error", (object?)item.Error ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static IconTransaction? ReadTransactionById(SqliteConnection connection, Guid transactionId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, state, created_utc, updated_utc, note
            FROM icon_transactions WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", transactionId.ToString("N"));

        IconTransaction? transaction = null;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                transaction = ReadTransaction(reader);
            }
        }

        if (transaction is null)
        {
            return null;
        }

        using var itemsCommand = connection.CreateCommand();
        itemsCommand.CommandText = """
            SELECT folder_path, expected_identity, snapshot_id, target_snapshot_id,
                   target_icon_path, target_icon_index, state, error
            FROM icon_transaction_items WHERE transaction_id = $tx;
            """;
        itemsCommand.Parameters.AddWithValue("$tx", transactionId.ToString("N"));

        using var itemsReader = itemsCommand.ExecuteReader();
        while (itemsReader.Read())
        {
            transaction.Items.Add(ReadItem(itemsReader, transactionId));
        }

        return transaction;
    }

    private static IReadOnlyList<IconTransaction> ReadTransactions(
        SqliteConnection connection,
        string? whereClause,
        int limit)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT id, kind, state, created_utc, updated_utc, note
            FROM icon_transactions
            {(whereClause is null ? string.Empty : "WHERE " + whereClause)}
            ORDER BY created_utc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var transactions = new List<IconTransaction>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                transactions.Add(ReadTransaction(reader));
            }
        }

        foreach (var transaction in transactions)
        {
            using var itemsCommand = connection.CreateCommand();
            itemsCommand.CommandText = """
                SELECT folder_path, expected_identity, snapshot_id, target_snapshot_id,
                       target_icon_path, target_icon_index, state, error
                FROM icon_transaction_items WHERE transaction_id = $tx;
                """;
            itemsCommand.Parameters.AddWithValue("$tx", transaction.Id.ToString("N"));

            using var itemsReader = itemsCommand.ExecuteReader();
            while (itemsReader.Read())
            {
                transaction.Items.Add(ReadItem(itemsReader, transaction.Id));
            }
        }

        return transactions;
    }

    private static IconTransaction ReadTransaction(SqliteDataReader reader) => new()
    {
        Id = Guid.ParseExact(reader.GetString(0), "N"),
        Kind = (TransactionKind)reader.GetInt32(1),
        State = (TransactionState)reader.GetInt32(2),
        CreatedUtc = DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        UpdatedUtc = DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        Note = reader.IsDBNull(5) ? null : reader.GetString(5),
    };

    private static TransactionItem ReadItem(SqliteDataReader reader, Guid transactionId)
    {
        FolderIdentity? identity = null;
        if (!reader.IsDBNull(1) && FolderIdentity.TryParse(reader.GetString(1), out var parsed))
        {
            identity = parsed;
        }

        return new TransactionItem
        {
            TransactionId = transactionId,
            FolderPath = reader.GetString(0),
            ExpectedIdentity = identity,
            SnapshotId = reader.IsDBNull(2) ? null : reader.GetString(2),
            TargetSnapshotId = reader.IsDBNull(3) ? null : reader.GetString(3),
            TargetIconPath = reader.IsDBNull(4) ? null : reader.GetString(4),
            TargetIconIndex = reader.GetInt32(5),
            State = (TransactionItemState)reader.GetInt32(6),
            Error = reader.IsDBNull(7) ? null : reader.GetString(7),
        };
    }
}