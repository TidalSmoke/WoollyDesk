namespace WoollyDesk.Domain.Abstractions;

/// <summary>
/// 当前用户级开机启动。只能写入 HKCU Run，不请求管理员权限。
/// </summary>
public interface IAutoStartService
{
    bool IsEnabled();

    bool TrySetEnabled(bool enabled, string executablePath);
}