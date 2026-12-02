using System.Globalization;
using Microsoft.Extensions.Logging;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Domain.Icons;

namespace WoollyDesk.Application.Desktop;

/// <summary>
/// 桌面图标大小编排：校验范围、保存原值、应用、冲突保护与恢复。
/// 只调用桌面视图端口，不接触文件夹或用户文件。
/// </summary>
public sealed class DesktopIconSizeManager
{
    public const int MinSize = 32;
    public const int MaxSize = 256;

    private readonly IDesktopIconSizeService _service;
    private readonly IAppSettingsRepository _settings;
    private readonly ILogger<DesktopIconSizeManager> _logger;

    public DesktopIconSizeManager(
        IDesktopIconSizeService service,
        IAppSettingsRepository settings,
        ILogger<DesktopIconSizeManager> logger)
    {
        _service = service;
        _settings = settings;
        _logger = logger;
    }

    public async Task<DesktopIconSizeState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var current = _service.GetCurrentSize();
        var backup = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup, cancellationToken));
        var applied = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeApplied, cancellationToken));

        return new DesktopIconSizeState(current, backup, applied, backup.HasValue);
    }

    public async Task<DesktopIconSizeResult> ApplyAsync(
        int pixels,
        CancellationToken cancellationToken = default)
    {
        if (pixels is < MinSize or > MaxSize)
        {
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.InvalidSize,
                null,
                null,
                $"图标大小必须在 {MinSize}–{MaxSize}px 之间。");
        }

        int current;
        try
        {
            current = _service.GetCurrentSize();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取桌面图标大小失败。");
            return Unsupported();
        }

        var backup = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup, cancellationToken));
        var applied = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeApplied, cancellationToken));

        if (current == pixels)
        {
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Success,
                current,
                backup,
                $"桌面图标已经是 {current}px。");
        }

        // 首次应用保存原值；如果用户在外部改过大小，以当前值作为新的“原大小”。
        if (backup is null || (applied is not null && current != applied))
        {
            backup = current;
        }

        try
        {
            _service.SetSize(pixels);
            var actual = _service.GetCurrentSize();

            await _settings.SetAsync(AppSettingKeys.DesktopIconSizeBackup, backup.Value.ToString(CultureInfo.InvariantCulture), cancellationToken);
            await _settings.SetAsync(AppSettingKeys.DesktopIconSizeApplied, actual.ToString(CultureInfo.InvariantCulture), cancellationToken);

            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Success,
                actual,
                backup,
                $"桌面图标大小已调整为 {actual}px（原大小 {backup}px）。");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "设置桌面图标大小失败。");
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Failed,
                current,
                backup,
                "无法调整桌面图标大小；当前桌面未改变。");
        }
    }

    public async Task<DesktopIconSizeResult> RestoreAsync(CancellationToken cancellationToken = default)
    {
        var backup = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeBackup, cancellationToken));
        var applied = ParseSize(await _settings.GetAsync(AppSettingKeys.DesktopIconSizeApplied, cancellationToken));

        if (backup is null)
        {
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.NoBackup,
                null,
                null,
                "没有保存过桌面图标原大小。");
        }

        int current;
        try
        {
            current = _service.GetCurrentSize();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取桌面图标大小失败。");
            return Unsupported();
        }

        if (current != backup && applied is not null && current != applied)
        {
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Conflict,
                current,
                backup,
                "桌面图标大小已被外部修改，已停止恢复以避免覆盖你的设置。");
        }

        if (current == backup)
        {
            await ClearBackupAsync(cancellationToken);
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Success,
                current,
                null,
                $"桌面图标已经是原来的 {backup}px。");
        }

        try
        {
            _service.SetSize(backup.Value);
            var actual = _service.GetCurrentSize();
            await ClearBackupAsync(cancellationToken);

            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Success,
                actual,
                null,
                $"已恢复桌面图标原大小 {actual}px。");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "恢复桌面图标大小失败。");
            return new DesktopIconSizeResult(
                DesktopIconSizeStatus.Failed,
                current,
                backup,
                "无法恢复桌面图标大小；当前桌面未改变。");
        }
    }

    private Task ClearBackupAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(
            _settings.SetAsync(AppSettingKeys.DesktopIconSizeBackup, string.Empty, cancellationToken),
            _settings.SetAsync(AppSettingKeys.DesktopIconSizeApplied, string.Empty, cancellationToken));

    private static DesktopIconSizeResult Unsupported() =>
        new(
            DesktopIconSizeStatus.Unsupported,
            null,
            null,
            "当前 Windows 桌面不支持即时调整图标大小。");

    private static int? ParseSize(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)
            ? size
            : null;
}