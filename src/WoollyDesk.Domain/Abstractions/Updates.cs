using WoollyDesk.Domain.Updates;

namespace WoollyDesk.Domain.Abstractions;

/// <summary>
/// 只读的版本发布源。实现必须使用 HTTPS，并且不得向发布源发送本地桌面或用户数据。
/// </summary>
public interface IUpdateFeed
{
    Task<AppRelease?> GetLatestAsync(CancellationToken cancellationToken = default);
}