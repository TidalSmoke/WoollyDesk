using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Updates;

namespace WoollyDesk.Infrastructure.Updates;

/// <summary>
/// 从 GitHub Releases 读取最新稳定版本。只读取公开的版本元数据；不发送任何本地数据。
/// </summary>
public sealed class GitHubReleaseFeed : IUpdateFeed
{
    public const string ApiUrl = "https://api.github.com/repos/TidalSmoke/WoollyDesk/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/TidalSmoke/WoollyDesk/releases/latest";

    private const int MaxResponseCharacters = 1_000_000;

    private readonly HttpClient _http;
    private readonly ILogger<GitHubReleaseFeed> _logger;

    public GitHubReleaseFeed(HttpClient http, ILogger<GitHubReleaseFeed> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<AppRelease?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("WoollyDesk-UpdateChecker", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateFeedException(
                $"GitHub Releases 返回 HTTP {(int)response.StatusCode}（{response.ReasonPhrase}）。");
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (json.Length > MaxResponseCharacters)
        {
            throw new UpdateFeedException("GitHub Releases 响应过大，已拒绝解析。");
        }

        var release = Parse(json);
        if (release is not null)
        {
            _logger.LogInformation(
                "已读取最新版本 {Version}，发布页 {Url}。",
                release.VersionText,
                release.ReleasePageUrl);
        }

        return release;
    }

    /// <summary>解析 GitHub Releases API 响应。非正式版本（draft / prerelease）返回 null。</summary>
    public static AppRelease? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object ||
            GetBoolean(root, "draft") ||
            GetBoolean(root, "prerelease"))
        {
            return null;
        }

        var tagName = GetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return null;
        }

        var versionText = tagName.Trim().TrimStart('v', 'V');
        var releaseUrl = GetString(root, "html_url");
        if (!IsHttpsUrl(releaseUrl))
        {
            releaseUrl = ReleasesPageUrl;
        }

        var installerUrl = FindInstallerUrl(root);
        var publishedAt = DateTimeOffset.TryParse(
            GetString(root, "published_at"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsedDate)
            ? parsedDate
            : (DateTimeOffset?)null;

        var title = GetString(root, "name");
        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"WoollyDesk {versionText}";
        }

        return new AppRelease(
            tagName.Trim(),
            versionText,
            title.Trim(),
            GetString(root, "body") ?? string.Empty,
            releaseUrl!,
            installerUrl,
            publishedAt);
    }

    private static string? FindInstallerUrl(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? firstExecutable = null;

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = GetString(asset, "name") ?? string.Empty;
            var url = GetString(asset, "browser_download_url");

            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !IsHttpsUrl(url))
            {
                continue;
            }

            firstExecutable ??= url;
            if (name.Contains("setup", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
        }

        return firstExecutable;
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool GetBoolean(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.True;

    private static bool IsHttpsUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}

public sealed class UpdateFeedException : Exception
{
    public UpdateFeedException(string message)
        : base(message)
    {
    }

    public UpdateFeedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}