using System.Runtime.InteropServices;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Windows.Interop;

namespace WoollyDesk.Windows.Shell;

/// <summary>
/// 通过 Explorer 桌面视图的 IFolderView2 调整全局图标大小。
/// 不写注册表、不重启 Explorer、不触碰文件夹或 desktop.ini。
/// 必须在 STA 线程（WPF UI 线程）调用。
/// </summary>
public sealed class WindowsDesktopIconSizeService : IDesktopIconSizeService
{
    public int GetCurrentSize() =>
        WithDesktopView(static view =>
        {
            ThrowIfFailed(view.GetViewModeAndIconSize(out _, out var size));
            return size;
        });

    public void SetSize(int pixels)
    {
        if (pixels is < 16 or > 512)
        {
            throw new ArgumentOutOfRangeException(nameof(pixels), "桌面图标大小超出安全范围。");
        }

        WithDesktopView(view =>
        {
            ThrowIfFailed(view.SetViewModeAndIconSize(ShellFolderViewInterop.FvmIcon, pixels));
            return true;
        });
    }

    private static T WithDesktopView<T>(Func<ShellFolderViewInterop.IFolderView2, T> action)
    {
        object? windowsObject = null;
        object? providerObject = null;
        object? browserObject = null;
        object? viewObject = null;

        try
        {
            windowsObject = new ShellFolderViewInterop.ShellWindows();
            var windows = (ShellFolderViewInterop.IShellWindows)windowsObject;
            var location = new ShellFolderViewInterop.ShellVariant
            {
                vt = 3, // VT_I4
                lVal = ShellFolderViewInterop.CsidlDesktop,
            };
            var root = new ShellFolderViewInterop.ShellVariant
            {
                vt = 0, // VT_EMPTY
            };

            var hr = windows.FindWindowSW(
                ref location,
                ref root,
                ShellFolderViewInterop.SwcDesktop,
                out _,
                ShellFolderViewInterop.SwfoNeedDispatch,
                out var dispatch);
            ThrowIfFailed(hr);

            if (dispatch == IntPtr.Zero)
            {
                throw new InvalidOperationException("未找到 Windows 桌面视图。");
            }

            providerObject = Marshal.GetObjectForIUnknown(dispatch);
            var provider = (ShellFolderViewInterop.IServiceProvider)providerObject;
            var service = ShellFolderViewInterop.SidStopLevelBrowser;
            var browserId = typeof(ShellFolderViewInterop.IShellBrowser).GUID;

            hr = provider.QueryService(ref service, ref browserId, out var browserPointer);
            ThrowIfFailed(hr);

            if (browserPointer == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法获取桌面浏览器视图。");
            }

            browserObject = Marshal.GetObjectForIUnknown(browserPointer);
            var browser = (ShellFolderViewInterop.IShellBrowser)browserObject;

            hr = browser.QueryActiveShellView(out var viewPointer);
            ThrowIfFailed(hr);

            if (viewPointer == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法获取桌面图标视图。");
            }

            viewObject = Marshal.GetObjectForIUnknown(viewPointer);
            return action((ShellFolderViewInterop.IFolderView2)viewObject);
        }
        finally
        {
            Release(viewObject);
            Release(browserObject);
            Release(providerObject);
            Release(windowsObject);
        }
    }

    private static void ThrowIfFailed(int hr)
    {
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.FinalReleaseComObject(value);
        }
    }
}