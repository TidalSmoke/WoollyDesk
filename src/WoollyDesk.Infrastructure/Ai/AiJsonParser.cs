using System.Text.Json;
using System.Text.Json.Serialization;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Domain.Categories;

namespace WoollyDesk.Infrastructure.Ai;

/// <summary>
/// 严格解析 AI 返回的 JSON：
/// - 只接受已请求的 folder_id；
/// - 只接受合法分类 key；
/// - confidence 仅作参考并收敛到 [0,1]；
/// - reason 限长并清理换行/控制字符；
/// - 重复 folder_id 只取第一条。
/// </summary>
public static class AiJsonParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static bool TryParse(
        string? content,
        IReadOnlySet<string> validFolderIds,
        out IReadOnlyList<AiClassificationItem> items,
        out string? error)
    {
        items = [];
        error = null;

        if (string.IsNullOrWhiteSpace(content))
        {
            error = "AI 返回内容为空。";
            return false;
        }

        var json = ExtractJson(content);
        if (json is null)
        {
            error = "AI 返回内容中未找到 JSON。";
            return false;
        }

        AiResponseDto? response;
        try
        {
            response = JsonSerializer.Deserialize<AiResponseDto>(json, Options);
        }
        catch (JsonException)
        {
            error = "AI 返回的 JSON 无法解析。";
            return false;
        }

        if (response?.Results is null || response.Results.Count == 0)
        {
            error = "AI 未返回分类结果。";
            return false;
        }

        var results = new List<AiClassificationItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in response.Results)
        {
            if (string.IsNullOrWhiteSpace(item.FolderId) ||
                !validFolderIds.Contains(item.FolderId) ||
                !seen.Add(item.FolderId))
            {
                continue;
            }

            if (!CategoryCatalog.TryParse(item.CategoryId, out var category))
            {
                continue;
            }

            var confidence = item.Confidence is { } value && double.IsFinite(value)
                ? Math.Clamp(value, 0, 1)
                : 0;

            var reason = SanitizeReason(item.Reason);

            results.Add(new AiClassificationItem(
                item.FolderId,
                CategoryCatalog.ToKey(category),
                confidence,
                reason));
        }

        if (results.Count == 0)
        {
            error = "AI 未返回有效分类结果。";
            return false;
        }

        items = results;
        return true;
    }

    private static string? ExtractJson(string content)
    {
        var text = content.Trim();

        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = text.IndexOf('\n');
            if (firstNewLine >= 0)
            {
                text = text[(firstNewLine + 1)..];
            }

            var fence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (fence >= 0)
            {
                text = text[..fence];
            }

            text = text.Trim();
        }

        var openBrace = text.IndexOf('{');
        var closeBrace = text.LastIndexOf('}');
        if (openBrace >= 0 && closeBrace > openBrace)
        {
            return text[openBrace..(closeBrace + 1)];
        }

        var openBracket = text.IndexOf('[');
        var closeBracket = text.LastIndexOf(']');
        if (openBracket >= 0 && closeBracket > openBracket)
        {
            // 兼容直接返回数组的模型。
            return "{\"results\":" + text[openBracket..(closeBracket + 1)] + "}";
        }

        return null;
    }

    private static string? SanitizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var cleaned = new string(reason
            .Where(static ch => !char.IsControl(ch) || ch is ' ')
            .ToArray())
            .Trim();

        if (cleaned.Length > 200)
        {
            cleaned = cleaned[..200];
        }

        return cleaned.Length == 0 ? null : cleaned;
    }

    private sealed class AiResponseDto
    {
        public List<AiResultDto>? Results { get; set; }
    }

    private sealed class AiResultDto
    {
        public string? FolderId { get; set; }

        public string? CategoryId { get; set; }

        public double? Confidence { get; set; }

        public string? Reason { get; set; }
    }
}