using System.Text.Json;
using System.Text.Json.Serialization;

namespace WoollyDesk.Infrastructure.Persistence;

public static class WoollyJson
{
    /// <summary>事务日志 / 快照元数据：camelCase + 枚举字符串，便于人工排查。</summary>
    public static JsonSerializerOptions Journal { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>主题清单：snake_case，兼容手写与第三方主题。</summary>
    public static JsonSerializerOptions Manifest { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}