namespace WoollyDesk.Domain.Ai;

/// <summary>
/// AI 服务商客户端。实现必须：
/// 1. 只发送文件夹名称与分类描述，不发送绝对路径或文件内容；
/// 2. 对返回值做严格结构与分类校验；
/// 3. 不在日志/异常中包含 API Key。
/// </summary>
public interface IAiProviderClient
{
    Task<AiClassificationResult> ClassifyAsync(
        AiProviderConfig config,
        string? apiKey,
        IReadOnlyList<AiFolderInput> folders,
        CancellationToken cancellationToken = default);

    Task<AiConnectionTestResult> TestConnectionAsync(
        AiProviderConfig config,
        string? apiKey,
        CancellationToken cancellationToken = default);
}

public interface IAiProviderConfigRepository
{
    Task<IReadOnlyList<AiProviderConfig>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<AiProviderConfig?> GetAsync(string providerId, CancellationToken cancellationToken = default);

    Task SaveAsync(AiProviderConfig config, CancellationToken cancellationToken = default);
}

/// <summary>API Key 安全存储（DPAPI / 凭据管理器）。禁止明文落盘。</summary>
public interface ICredentialStore
{
    bool HasSecret(string key);

    string? GetSecret(string key);

    void SetSecret(string key, string? secret);
}