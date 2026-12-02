using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Ai;

namespace WoollyDesk.Infrastructure.Ai;

/// <summary>
/// OpenAI 兼容协议（OpenAI / DeepSeek / 自定义）与 Ollama 的客户端。
/// 请求只包含文件夹名称与分类描述；API Key 仅放在请求头，不写日志。
/// </summary>
public sealed class AiProviderClient : IAiProviderClient
{
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _http;
    private readonly ILogger<AiProviderClient> _logger;

    public AiProviderClient(HttpClient http, ILogger<AiProviderClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<AiClassificationResult> ClassifyAsync(
        AiProviderConfig config,
        string? apiKey,
        IReadOnlyList<AiFolderInput> folders,
        CancellationToken cancellationToken = default)
    {
        if (folders.Count == 0)
        {
            return new AiClassificationResult(true, [], null, false);
        }

        var (system, user) = AiPromptBuilder.Build(folders);
        var validIds = folders.Select(static folder => folder.FolderId).ToHashSet(StringComparer.Ordinal);

        try
        {
            var content = config.Kind == AiProviderKind.Ollama
                ? await CallOllamaAsync(config, system, user, cancellationToken)
                : await CallOpenAiAsync(config, apiKey, system, user, cancellationToken);

            if (!AiJsonParser.TryParse(content, validIds, out var items, out var parseError))
            {
                _logger.LogWarning("AI 返回内容未通过校验：{Error}", parseError);
                return AiClassificationResult.Failure(parseError ?? "AI 返回内容无效。", false);
            }

            return new AiClassificationResult(true, items, null, false);
        }
        catch (AiProviderException ex)
        {
            _logger.LogWarning("AI 调用失败：{Message}", ex.Message);
            return AiClassificationResult.Failure(ex.Message, ex.IsTransient);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AiClassificationResult.Failure($"AI 请求超时（{config.TimeoutSeconds} 秒）。", true);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "无法连接 AI 服务。");
            return AiClassificationResult.Failure("无法连接 AI 服务：" + ex.Message, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "AI 调用发生未预期错误。");
            return AiClassificationResult.Failure("AI 调用失败：" + ex.Message, false);
        }
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(
        AiProviderConfig config,
        string? apiKey,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(config.TimeoutSeconds, 5, 180)));

        try
        {
            using var request = config.Kind == AiProviderKind.Ollama
                ? new HttpRequestMessage(HttpMethod.Get, BuildEndpoint(config.BaseUrl, "/api/tags"))
                : CreateModelsRequest(config, apiKey);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);

            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionTestResult(true, $"连接成功（HTTP {(int)response.StatusCode}）。");
            }

            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    new AiConnectionTestResult(false, "认证失败，请检查 API Key。"),
                HttpStatusCode.NotFound =>
                    new AiConnectionTestResult(false, "服务地址无效或未提供模型列表接口（HTTP 404）。"),
                _ => new AiConnectionTestResult(false, $"服务返回 HTTP {(int)response.StatusCode}。"),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AiConnectionTestResult(false, "连接超时。");
        }
        catch (HttpRequestException ex)
        {
            return new AiConnectionTestResult(false, "无法连接：" + ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AiConnectionTestResult(false, "连接测试失败：" + ex.Message);
        }
    }

    private async Task<string> CallOpenAiAsync(
        AiProviderConfig config,
        string? apiKey,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(config.TimeoutSeconds, 5, 180)));

        var endpoint = BuildEndpoint(config.BaseUrl, "/chat/completions");
        var content = await SendChatAsync(endpoint, config, apiKey, system, user, includeJsonFormat: true, timeout.Token);

        if (content is null)
        {
            // 部分兼容服务不支持 response_format，去掉后重试一次。
            content = await SendChatAsync(endpoint, config, apiKey, system, user, includeJsonFormat: false, timeout.Token);
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            throw new AiProviderException("AI 返回了空内容。", false);
        }

        using var document = JsonDocument.Parse(content);
        if (!document.RootElement.TryGetProperty("choices", out var choices) ||
            choices.GetArrayLength() == 0 ||
            !choices[0].TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var messageContent) ||
            messageContent.ValueKind != JsonValueKind.String)
        {
            throw new AiProviderException("AI 响应结构不符合预期。", false);
        }

        return messageContent.GetString() ?? string.Empty;
    }

    private async Task<string?> SendChatAsync(
        Uri endpoint,
        AiProviderConfig config,
        string? apiKey,
        string system,
        string user,
        bool includeJsonFormat,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = config.Model,
            ["messages"] = new object[]
            {
                new Dictionary<string, object?> { ["role"] = "system", ["content"] = system },
                new Dictionary<string, object?> { ["role"] = "user", ["content"] = user },
            },
            ["temperature"] = 0.2,
        };

        if (includeJsonFormat)
        {
            payload["response_format"] = new Dictionary<string, object?> { ["type"] = "json_object" };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: PayloadJson),
        };

        if (config.Kind != AiProviderKind.Ollama && !string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);

        if (response.StatusCode == HttpStatusCode.BadRequest && includeJsonFormat)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw MapHttpError(response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (body.Length > 1_000_000)
        {
            throw new AiProviderException("AI 响应体超过限制。", false);
        }

        return body;
    }

    private async Task<string> CallOllamaAsync(
        AiProviderConfig config,
        string system,
        string user,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(config.TimeoutSeconds, 5, 180)));

        var endpoint = BuildEndpoint(config.BaseUrl, "/api/chat");
        var payload = new Dictionary<string, object?>
        {
            ["model"] = config.Model,
            ["messages"] = new object[]
            {
                new Dictionary<string, object?> { ["role"] = "system", ["content"] = system },
                new Dictionary<string, object?> { ["role"] = "user", ["content"] = user },
            },
            ["stream"] = false,
            ["format"] = "json",
            ["options"] = new Dictionary<string, object?> { ["temperature"] = 0.2 },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: PayloadJson),
        };

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);

        if (!response.IsSuccessStatusCode)
        {
            throw MapHttpError(response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var messageContent) ||
            messageContent.ValueKind != JsonValueKind.String)
        {
            throw new AiProviderException("Ollama 响应结构不符合预期。", false);
        }

        return messageContent.GetString() ?? string.Empty;
    }

    private static HttpRequestMessage CreateModelsRequest(AiProviderConfig config, string? apiKey)
    {
        var endpoint = config.BaseUrl.TrimEnd('/');
        if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            endpoint = endpoint[..^"/chat/completions".Length];
        }

        var request = new HttpRequestMessage(HttpMethod.Get, endpoint + "/models");
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return request;
    }

    private static Uri BuildEndpoint(string baseUrl, string suffix)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (suffix == "/chat/completions" &&
            trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(trimmed);
        }

        if (suffix == "/api/chat" && trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(trimmed);
        }

        return new Uri(trimmed + suffix);
    }

    private static AiProviderException MapHttpError(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new AiProviderException("认证失败，请检查 API Key。", false),
        HttpStatusCode.TooManyRequests =>
            new AiProviderException("AI 服务请求过于频繁（HTTP 429）。", true),
        HttpStatusCode.BadRequest =>
            new AiProviderException("AI 请求被拒绝（HTTP 400），请检查模型与地址。", false),
        _ when (int)status >= 500 =>
            new AiProviderException($"AI 服务暂时不可用（HTTP {(int)status}）。", true),
        _ => new AiProviderException($"AI 服务返回 HTTP {(int)status}。", false),
    };

    private sealed class AiProviderException(string message, bool isTransient) : Exception(message)
    {
        public bool IsTransient { get; } = isTransient;
    }
}