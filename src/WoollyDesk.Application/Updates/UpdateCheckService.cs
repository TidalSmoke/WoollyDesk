using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Updates;

namespace WoollyDesk.Application.Updates;

/// <summary>
/// 更新检查：读取 GitHub Releases、比较版本、保存“启动时检查”偏好。
/// 检查只读，不下载、不安装、不修改任何文件；网络失败不影响程序其他功能。
/// </summary>
public sealed class UpdateCheckService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly IUpdateFeed _feed;
    private readonly IAppSettingsRepository _settings;
    private readonly ILogger<UpdateCheckService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public UpdateCheckService(
        IUpdateFeed feed,
        IAppSettingsRepository settings,
        string currentVersion,
        ILogger<UpdateCheckService> logger)
    {
        _feed = feed;
        _settings = settings;
        _logger = logger;

        CurrentVersion = AppVersion.TryParse(currentVersion, out var parsed)
            ? parsed.ToString()
            : currentVersion;
    }

    public string CurrentVersion { get; }

    public UpdateCheckResult? LastResult { get; private set; }

    public async Task<bool> IsStartupCheckEnabledAsync(CancellationToken cancellationToken = default)
    {
        var value = await _settings.GetAsync(AppSettingKeys.UpdateCheckOnStartup, cancellationToken);
        return !string.Equals(value, "0", StringComparison.Ordinal);
    }

    public Task SetStartupCheckEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(
            AppSettingKeys.UpdateCheckOnStartup,
            enabled ? "1" : "0",
            cancellationToken);

    /// <summary>启动时检查；用户关闭自动检查或没有可用更新时返回 null。</summary>
    public async Task<UpdateCheckResult?> CheckOnStartupAsync(CancellationToken cancellationToken = default)
    {
        if (!await IsStartupCheckEnabledAsync(cancellationToken))
        {
            return null;
        }

        return await CheckNowAsync(cancellationToken);
    }

    public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);

            try
            {
                var release = await _feed.GetLatestAsync(timeout.Token).ConfigureAwait(false);
                var result = Evaluate(release);
                LastResult = result;
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return Remember(new UpdateCheckResult(
                    UpdateCheckStatus.Failed,
                    CurrentVersion,
                    null,
                    "检查更新超时，请检查网络后重试。",
                    DateTimeOffset.UtcNow));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "检查更新失败。");
                return Remember(new UpdateCheckResult(
                    UpdateCheckStatus.Failed,
                    CurrentVersion,
                    null,
                    "无法连接到 GitHub Releases，请检查网络后重试。",
                    DateTimeOffset.UtcNow));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>启动时只对每个新版本提示一次，用户选择稍后也不会反复打扰。</summary>
    public async Task<bool> ShouldNotifyAsync(
        UpdateCheckResult result,
        CancellationToken cancellationToken = default)
    {
        if (!result.HasUpdate || result.Release is null)
        {
            return false;
        }

        var notified = await _settings.GetAsync(
            AppSettingKeys.UpdateLastNotifiedVersion,
            cancellationToken);

        return !string.Equals(notified, result.Release.VersionText, StringComparison.OrdinalIgnoreCase);
    }

    public Task MarkNotifiedAsync(string version, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(
            AppSettingKeys.UpdateLastNotifiedVersion,
            version,
            cancellationToken);

    private UpdateCheckResult Evaluate(AppRelease? release)
    {
        var checkedAt = DateTimeOffset.UtcNow;

        if (release is null)
        {
            return Remember(new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                CurrentVersion,
                null,
                "GitHub 上暂时没有可用的正式版本。",
                checkedAt));
        }

        if (!AppVersion.TryParse(release.VersionText, out var latest))
        {
            return Remember(new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                CurrentVersion,
                release,
                "最新版本号格式无法识别，已停止比较。",
                checkedAt));
        }

        if (!AppVersion.TryParse(CurrentVersion, out var current))
        {
            return Remember(new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                CurrentVersion,
                release,
                "当前程序版本号格式无法识别，已停止比较。",
                checkedAt));
        }

        if (latest > current)
        {
            return Remember(new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                CurrentVersion,
                release,
                $"发现新版本 v{latest}（当前 v{current}）。",
                checkedAt));
        }

        return Remember(new UpdateCheckResult(
            UpdateCheckStatus.UpToDate,
            CurrentVersion,
            release,
            $"当前已是最新版本（v{current}）。",
            checkedAt));
    }

    private UpdateCheckResult Remember(UpdateCheckResult result)
    {
        LastResult = result;
        return result;
    }
}