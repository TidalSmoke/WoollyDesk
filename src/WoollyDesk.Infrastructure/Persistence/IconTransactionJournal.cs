using System.Text.Json;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Transactions;
using WoollyDesk.Infrastructure.Storage;

namespace WoollyDesk.Infrastructure.Persistence;

/// <summary>
/// 独立事务日志（每事务一个 JSON 文件，原子写入）。
/// 数据库损坏时恢复流程仍以本日志为准。
/// </summary>
public sealed class IconTransactionJournal
{
    private readonly AppPaths _paths;
    private readonly ILogger<IconTransactionJournal> _logger;

    public IconTransactionJournal(AppPaths paths, ILogger<IconTransactionJournal> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public Task WriteAsync(IconTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_paths.JournalDirectory);
        var path = GetPath(transaction.Id);
        var json = JsonSerializer.Serialize(transaction, WoollyJson.Journal);
        AtomicFile.WriteAllText(path, json);
        return Task.CompletedTask;
    }

    public IconTransaction? Read(Guid transactionId)
    {
        var path = GetPath(transactionId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return ReadFile(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "读取事务日志失败：{Path}", path);
            return null;
        }
    }

    public IReadOnlyList<IconTransaction> ReadAll()
    {
        if (!Directory.Exists(_paths.JournalDirectory))
        {
            return [];
        }

        var result = new List<IconTransaction>();
        foreach (var file in Directory.EnumerateFiles(_paths.JournalDirectory, "*.json"))
        {
            try
            {
                var transaction = ReadFile(file);
                if (transaction is not null)
                {
                    result.Add(transaction);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "跳过损坏的事务日志：{Path}", file);
            }
        }

        return result.OrderBy(t => t.CreatedUtc).ToList();
    }

    /// <summary>数据库可用时清理已完成事务的日志文件（保留时间由调用方决定，默认不清理）。</summary>
    public void Delete(Guid transactionId)
    {
        var path = GetPath(transactionId);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "删除事务日志失败：{Path}", path);
        }
    }

    private string GetPath(Guid transactionId) =>
        Path.Combine(_paths.JournalDirectory, transactionId.ToString("N") + ".json");

    private static IconTransaction? ReadFile(string path)
    {
        var transaction = JsonSerializer.Deserialize<IconTransaction>(File.ReadAllBytes(path), WoollyJson.Journal);
        if (transaction is null)
        {
            return null;
        }

        foreach (var item in transaction.Items)
        {
            item.TransactionId = transaction.Id;
        }

        return transaction;
    }
}