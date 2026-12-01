using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WoollyDesk.Domain.Abstractions;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run 开机启动。
/// 仅当前用户、仅显式启用时写入；失败返回 false，不抛异常给 UI。
/// </summary>
public sealed class RegistryAutoStartService : IAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WoollyDesk";

    private readonly ILogger<RegistryAutoStartService> _logger;

    public RegistryAutoStartService(ILogger<RegistryAutoStartService> logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _logger.LogWarning(ex, "读取开机启动状态失败。");
            return false;
        }
    }

    public bool TrySetEnabled(bool enabled, string executablePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    return false;
                }

                key.SetValue(ValueName, executablePath, RegistryValueKind.String);
                _logger.LogInformation("已启用开机启动：{Path}", executablePath);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                _logger.LogInformation("已关闭开机启动。");
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _logger.LogWarning(ex, "写入开机启动设置失败。");
            return false;
        }
    }
}