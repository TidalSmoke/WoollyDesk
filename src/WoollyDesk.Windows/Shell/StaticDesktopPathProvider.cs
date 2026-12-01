using WoollyDesk.Domain.Abstractions;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// 固定桌面路径提供者，仅供开发工具、沙箱演示与测试使用。
/// 生产运行使用 <see cref="KnownFolderDesktopPathProvider"/>。
/// </summary>
public sealed class StaticDesktopPathProvider(string path) : IDesktopPathProvider
{
    public string GetDesktopPath() => path;
}