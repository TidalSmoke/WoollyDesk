using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Updates;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Updates;
using WoollyDesk.Infrastructure.Updates;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class UpdateCheckTests
{
    [Theory]
    [InlineData("0.5.0", "0.6.0", false)]
    [InlineData("v0.6.0", "0.6.0", false)]
    [InlineData("1.0.0", "0.9.9", true)]
    [InlineData("0.6.1", "0.6.0", true)]
    [InlineData("v2.0", "1.99.99", true)]
    public void AppVersion_ComparesNormalizedVersions(string left, string right, bool expectedGreater)
    {
        Assert.True(AppVersion.TryParse(left, out var leftVersion));
        Assert.True(AppVersion.TryParse(right, out var rightVersion));

        Assert.Equal(expectedGreater, leftVersion > rightVersion);
    }

    [Theory]
    [InlineData("0.6.0")]
    [InlineData("v0.6.0")]
    [InlineData("1.2.3.4")]
    [InlineData("0.6.0-beta.1")]
    public void AppVersion_AcceptsCommonTags(string value)
    {
        Assert.True(AppVersion.TryParse(value, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.x.0")]
    [InlineData("-1.0")]
    public void AppVersion_RejectsInvalidValues(string value)
    {
        Assert.False(AppVersion.TryParse(value, out _));
    }

    [Fact]
    public async Task CheckNow_ReportsNewerRelease()
    {
        var settings = new MemorySettings();
        var feed = new FakeFeed
        {
            Release = CreateRelease("v0.6.0", "0.6.0"),
        };
        var service = CreateService(feed, settings, "0.5.0");

        var result = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.HasUpdate);
        Assert.Contains("0.6.0", result.Message);
        Assert.NotNull(service.LastResult);
    }

    [Fact]
    public async Task CheckNow_ReportsUpToDate()
    {
        var settings = new MemorySettings();
        var feed = new FakeFeed
        {
            Release = CreateRelease("v0.6.0", "0.6.0"),
        };
        var service = CreateService(feed, settings, "0.6.0");

        var result = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.False(result.HasUpdate);
        Assert.Contains("最新", result.Message);
    }

    [Fact]
    public async Task CheckNow_ReturnsFailureInsteadOfThrowing()
    {
        var settings = new MemorySettings();
        var feed = new FakeFeed
        {
            Error = new InvalidOperationException("network down"),
        };
        var service = CreateService(feed, settings, "0.6.0");

        var result = await service.CheckNowAsync();

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("无法连接", result.Message);
    }

    [Fact]
    public async Task StartupCheck_IsSkippedWhenDisabled()
    {
        var settings = new MemorySettings();
        await settings.SetAsync(AppSettingKeys.UpdateCheckOnStartup, "0");
        var feed = new FakeFeed
        {
            Release = CreateRelease("v0.6.0", "0.6.0"),
        };
        var service = CreateService(feed, settings, "0.5.0");

        var result = await service.CheckOnStartupAsync();

        Assert.Null(result);
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task StartupCheck_DefaultsToEnabled()
    {
        var settings = new MemorySettings();
        var feed = new FakeFeed
        {
            Release = CreateRelease("v0.6.0", "0.6.0"),
        };
        var service = CreateService(feed, settings, "0.5.0");

        var result = await service.CheckOnStartupAsync();

        Assert.NotNull(result);
        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task Notification_IsSuppressedAfterVersionWasNotified()
    {
        var settings = new MemorySettings();
        var feed = new FakeFeed
        {
            Release = CreateRelease("v0.6.0", "0.6.0"),
        };
        var service = CreateService(feed, settings, "0.5.0");
        var result = await service.CheckNowAsync();

        Assert.True(await service.ShouldNotifyAsync(result));
        await service.MarkNotifiedAsync("0.6.0");
        Assert.False(await service.ShouldNotifyAsync(result));
    }

    [Fact]
    public void GitHubReleaseFeed_ParsesInstallerAndReleasePage()
    {
        const string json = """
            {
              "tag_name": "v0.6.0",
              "name": "WoollyDesk V0.6.0",
              "body": "内置更新检查",
              "html_url": "https://github.com/TidalSmoke/WoollyDesk/releases/tag/v0.6.0",
              "published_at": "2026-12-02T12:00:00Z",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "WoollyDesk-0.6.0-win-x64-portable.zip", "browser_download_url": "https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.6.0/portable.zip" },
                { "name": "WoollyDesk-0.6.0-setup.exe", "browser_download_url": "https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.6.0/setup.exe" }
              ]
            }
            """;

        var release = GitHubReleaseFeed.Parse(json);

        Assert.NotNull(release);
        Assert.Equal("0.6.0", release!.VersionText);
        Assert.Equal(
            "https://github.com/TidalSmoke/WoollyDesk/releases/download/v0.6.0/setup.exe",
            release.InstallerUrl);
        Assert.Equal("2026-12-02T12:00:00Z", release.PublishedAtUtc?.ToString("yyyy-MM-ddTHH:mm:ssZ"));
    }

    [Theory]
    [InlineData("true", "false")]
    [InlineData("false", "true")]
    public void GitHubReleaseFeed_SkipsDraftAndPrerelease(string draft, string prerelease)
    {
        var json = $$"""
            {
              "tag_name": "v0.6.0",
              "html_url": "https://github.com/TidalSmoke/WoollyDesk/releases/tag/v0.6.0",
              "draft": {{draft}},
              "prerelease": {{prerelease}},
              "assets": []
            }
            """;

        Assert.Null(GitHubReleaseFeed.Parse(json));
    }

    private static UpdateCheckService CreateService(
        IUpdateFeed feed,
        IAppSettingsRepository settings,
        string currentVersion) =>
        new(feed, settings, currentVersion, NullLogger<UpdateCheckService>.Instance);

    private static AppRelease CreateRelease(string tag, string version) =>
        new(
            tag,
            version,
            $"WoollyDesk {version}",
            "更新说明",
            $"https://github.com/TidalSmoke/WoollyDesk/releases/tag/{tag}",
            $"https://github.com/TidalSmoke/WoollyDesk/releases/download/{tag}/WoollyDesk-{version}-setup.exe",
            DateTimeOffset.UtcNow);

    private sealed class FakeFeed : IUpdateFeed
    {
        public AppRelease? Release { get; init; }

        public Exception? Error { get; init; }

        public int Calls { get; private set; }

        public Task<AppRelease?> GetLatestAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Error is null
                ? Task.FromResult(Release)
                : Task.FromException<AppRelease?>(Error);
        }
    }

    private sealed class MemorySettings : IAppSettingsRepository
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }
    }
}