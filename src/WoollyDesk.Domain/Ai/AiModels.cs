using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Domain.Ai;

public enum AiProviderKind
{
    DeepSeek,
    OpenAi,
    Ollama,
    Custom,
}

public sealed record AiProviderConfig(
    string ProviderId,
    AiProviderKind Kind,
    bool Enabled,
    string BaseUrl,
    string Model,
    int TimeoutSeconds,
    int MaxConcurrency);

public sealed record AiFolderInput(string FolderId, string FolderName);

public sealed record AiClassificationItem(
    string FolderId,
    string CategoryKey,
    double Confidence,
    string? Reason);

public sealed record AiClassificationResult(
    bool Success,
    IReadOnlyList<AiClassificationItem> Items,
    string? Error,
    bool IsTransient)
{
    public static AiClassificationResult Failure(string error, bool transient) =>
        new(false, [], error, transient);
}

public sealed record AiConnectionTestResult(bool Success, string Message);

public static class AiProviderCatalog
{
    public const string DeepSeekId = "deepseek";
    public const string OpenAiId = "openai";
    public const string OllamaId = "ollama";
    public const string CustomId = "custom";

    public static IReadOnlyList<AiProviderConfig> Defaults { get; } =
    [
        new(DeepSeekId, AiProviderKind.DeepSeek, false, "https://api.deepseek.com", "deepseek-chat", 45, 2),
        new(OpenAiId, AiProviderKind.OpenAi, false, "https://api.openai.com/v1", "gpt-4o-mini", 45, 2),
        new(OllamaId, AiProviderKind.Ollama, false, "http://127.0.0.1:11434", "llama3.1", 60, 1),
        new(CustomId, AiProviderKind.Custom, false, string.Empty, string.Empty, 45, 1),
    ];

    public static AiProviderConfig DefaultFor(string providerId) =>
        Defaults.FirstOrDefault(config =>
            string.Equals(config.ProviderId, providerId, StringComparison.OrdinalIgnoreCase))
        ?? Defaults[0];

    public static string DisplayName(string providerId) => providerId.ToLowerInvariant() switch
    {
        DeepSeekId => "DeepSeek",
        OpenAiId => "OpenAI",
        OllamaId => "Ollama（本地）",
        CustomId => "自定义（OpenAI 兼容）",
        _ => providerId,
    };
}

public static class AiConfigValidator
{
    public static IReadOnlyList<string> Validate(AiProviderConfig config, bool requiresApiKey)
    {
        var errors = new List<string>();

        if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("服务地址必须是有效的 http/https 绝对地址。");
        }

        if (string.IsNullOrWhiteSpace(config.Model) || config.Model.Length > 120)
        {
            errors.Add("模型名称不能为空且不能超过 120 个字符。");
        }

        if (config.TimeoutSeconds is < 5 or > 180)
        {
            errors.Add("超时时间应在 5–180 秒之间。");
        }

        if (config.MaxConcurrency is < 1 or > 8)
        {
            errors.Add("最大并发应在 1–8 之间。");
        }

        if (requiresApiKey && config.Kind != AiProviderKind.Ollama && !config.Enabled)
        {
            // 未启用时不强制 API Key；启用后由 UI 提示。
        }

        return errors;
    }

    public static bool TryParseCategory(string? value, out CategoryId category) =>
        CategoryCatalog.TryParse(value, out category);
}