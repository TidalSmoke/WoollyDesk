namespace WoollyDesk.Domain.Abstractions;

/// <summary>
/// 桌面图标大小的只读/写入端口。实现必须只操作 Explorer 桌面视图，不得触碰文件夹内容。
/// 调用方应在 STA 线程（WPF UI 线程）上调用。
/// </summary>
public interface IDesktopIconSizeService
{
    /// <summary>读取当前桌面图标像素尺寸；失败时抛出 <see cref="InvalidOperationException"/>。</summary>
    int GetCurrentSize();

    /// <summary>设置当前桌面图标像素尺寸；失败时抛出异常。</summary>
    void SetSize(int pixels);
}