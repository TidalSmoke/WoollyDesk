using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Infrastructure.Persistence;

namespace WoollyDesk.Infrastructure.Ai;

/// <summary>AI 服务商配置存储；API Key 不在本表，使用独立 DPAPI 凭据文件。</summary>
public sealed class SqliteAiProviderConfigRepository : IAiProviderConfigRepository
{
    private readonly SqliteWoollyDatabase _database;
    private readonly ILogger<SqliteAiProviderConfigRepository> _logger;

    public SqliteAiProviderConfigRepository(
        SqliteWoollyDatabase database,
        ILogger<SqliteAiProviderConfigRepository> logger)
    {
        _database = database;
        _logger = logger;
    }

    public Task<IReadOnlyList<AiProviderConfig>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = AiProviderCatalog.Defaults.ToDictionary(
            static config => config.ProviderId,
            static config => config,
            StringComparer.OrdinalIgnoreCase);

        if (_database.TryOpen(out var connection, out _) && connection is not null)
        {
            try
            {
                using (connection)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = """
                        SELECT provider_id, enabled, base_url, model, timeout_seconds, max_concurrency
                        FROM ai_provider_configs;
                        """;

                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        var providerId = reader.GetString(0);
                        var kind = InferKind(providerId);
                        var config = new AiProviderConfig(
                            providerId,
                            kind,
                            reader.GetInt32(1) != 0,
                            reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                            reader.GetInt32(4),
                            reader.GetInt32(5));

                        result[providerId] = config;
                    }
                }
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "读取 AI 配置失败，使用默认配置。");
            }
        }

        return Task.FromResult<IReadOnlyList<AiProviderConfig>>(result.Values.ToList());
    }

    public async Task<AiProviderConfig?> GetAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        var all = await GetAllAsync(cancellationToken);
        return all.FirstOrDefault(config =>
            string.Equals(config.ProviderId, providerId, StringComparison.OrdinalIgnoreCase));
    }

    public Task SaveAsync(AiProviderConfig config, CancellationToken cancellationToken = default)
    {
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
                    INSERT INTO ai_provider_configs(
                        provider_id, enabled, base_url, model, timeout_seconds, max_concurrency, credential_target)
                    VALUES ($provider, $enabled, $base, $model, $timeout, $concurrency, $credential)
                    ON CONFLICT(provider_id) DO UPDATE SET
                        enabled = excluded.enabled,
                        base_url = excluded.base_url,
                        model = excluded.model,
                        timeout_seconds = excluded.timeout_seconds,
                        max_concurrency = excluded.max_concurrency,
                        credential_target = excluded.credential_target;
                    """;
                command.Parameters.AddWithValue("$provider", config.ProviderId);
                command.Parameters.AddWithValue("$enabled", config.Enabled ? 1 : 0);
                command.Parameters.AddWithValue("$base", config.BaseUrl);
                command.Parameters.AddWithValue("$model", config.Model);
                command.Parameters.AddWithValue("$timeout", config.TimeoutSeconds);
                command.Parameters.AddWithValue("$concurrency", config.MaxConcurrency);
                command.Parameters.AddWithValue("$credential", "dpapi:" + config.ProviderId);
                command.ExecuteNonQuery();
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "保存 AI 配置失败：{ProviderId}", config.ProviderId);
        }

        return Task.CompletedTask;
    }

    private static AiProviderKind InferKind(string providerId) => providerId.ToLowerInvariant() switch
    {
        AiProviderCatalog.DeepSeekId => AiProviderKind.DeepSeek,
        AiProviderCatalog.OpenAiId => AiProviderKind.OpenAi,
        AiProviderCatalog.OllamaId => AiProviderKind.Ollama,
        _ => AiProviderKind.Custom,
    };
}