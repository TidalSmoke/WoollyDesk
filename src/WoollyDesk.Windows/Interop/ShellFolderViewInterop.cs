using System.Runtime.InteropServices;

namespace WoollyDesk.Windows.Interop;

/// <summary>
/// Explorer 桌面视图的 COM 互操作声明。仅用于调整桌面图标大小，
/// 不接触文件夹内容或 desktop.ini。
/// </summary>
internal static class ShellFolderViewInterop
{
    public const int CsidlDesktop = 0;
    public const int SwcDesktop = 8;
    public const int SwfoNeedDispatch = 1;
    public const int FvmIcon = 1;

    public static readonly Guid SidStopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");

    [StructLayout(LayoutKind.Explicit)]
    public struct ShellVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public int lVal;
    }

    [ComImport]
    [Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    public class ShellWindows
    {
    }

    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellWindows
    {
        [PreserveSig] int GetTypeInfoCount(out int count);
        [PreserveSig] int GetTypeInfo(int typeInfo, int lcid, out IntPtr info);
        [PreserveSig] int GetIDsOfNames(ref Guid riid, IntPtr names, int count, int lcid, IntPtr ids);
        [PreserveSig] int Invoke(int dispId, ref Guid riid, int lcid, ushort flags, IntPtr parameters, IntPtr result, IntPtr exceptionInfo, IntPtr argError);
        [PreserveSig] int get_Count(out int count);
        [PreserveSig] int Item(IntPtr index, out IntPtr dispatch);
        [PreserveSig] int NewEnum(out IntPtr unknown);
        [PreserveSig] int Register(IntPtr dispatch, int hwnd, int swClass, out int cookie);
        [PreserveSig] int RegisterPending(int threadId, IntPtr location, IntPtr root, int swClass, out int cookie);
        [PreserveSig] int Revoke(int cookie);
        [PreserveSig] int OnNavigate(int cookie, IntPtr location);
        [PreserveSig] int OnActivated(int cookie, [MarshalAs(UnmanagedType.Bool)] bool active);
        [PreserveSig] int FindWindowSW(ref ShellVariant location, ref ShellVariant root, int swClass, out IntPtr hwnd, int options, out IntPtr dispatch);
        [PreserveSig] int OnCreated(int cookie);
        [PreserveSig] int ProcessAttachDetach([MarshalAs(UnmanagedType.Bool)] bool attach);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr result);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enterMode);
        [PreserveSig] int InsertMenusSB(IntPtr menu, IntPtr menuWidths);
        [PreserveSig] int SetMenuSB(IntPtr menu, IntPtr oleMenu, IntPtr activeObject);
        [PreserveSig] int RemoveMenusSB(IntPtr menu);
        [PreserveSig] int SetStatusTextSB(IntPtr text);
        [PreserveSig] int EnableModelessSB([MarshalAs(UnmanagedType.Bool)] bool enable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr message, ushort id);
        [PreserveSig] int BrowseObject(IntPtr pidl, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr hwnd);
        [PreserveSig] int SendControlMsg(uint id, uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
        [PreserveSig] int QueryActiveShellView(out IntPtr view);
        [PreserveSig] int OnViewWindowActive(IntPtr view);
        [PreserveSig] int SetToolbarItems(IntPtr buttons, uint count, uint flags);
    }

    [ComImport]
    [Guid("1AF3A467-214F-4298-908E-06B03E0B39F9")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFolderView2
    {
        [PreserveSig] int GetCurrentViewMode(out int viewMode);
        [PreserveSig] int SetCurrentViewMode(int viewMode);
        [PreserveSig] int GetFolder(ref Guid riid, out IntPtr folder);
        [PreserveSig] int Item(int index, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        [PreserveSig] int Items(uint flags, ref Guid riid, out IntPtr items);
        [PreserveSig] int GetSelectionMarkedItem(out int item);
        [PreserveSig] int GetFocusedItem(out int item);
        [PreserveSig] int GetItemPosition(IntPtr pidl, out Point point);
        [PreserveSig] int GetSpacing(out Point point);
        [PreserveSig] int GetDefaultSpacing(out Point point);
        [PreserveSig] int GetAutoArrange();
        [PreserveSig] int SelectItem(int item, uint flags);
        [PreserveSig] int SelectAndPositionItems(uint count, IntPtr pidls, IntPtr points, uint flags);
        [PreserveSig] int SetGroupBy(IntPtr key, [MarshalAs(UnmanagedType.Bool)] bool ascending);
        [PreserveSig] int GetGroupBy(out IntPtr key, [MarshalAs(UnmanagedType.Bool)] out bool ascending);
        [PreserveSig] int SetViewProperty(IntPtr pidl, IntPtr key, IntPtr property);
        [PreserveSig] int GetViewProperty(IntPtr pidl, IntPtr key, IntPtr property);
        [PreserveSig] int SetTileViewProperties(IntPtr pidl, IntPtr list);
        [PreserveSig] int SetExtendedTileViewProperties(IntPtr pidl, IntPtr list);
        [PreserveSig] int SetText(int type, IntPtr text);
        [PreserveSig] int SetCurrentFolderFlags(int mask, int flags);
        [PreserveSig] int GetCurrentFolderFlags(out int flags);
        [PreserveSig] int GetSortColumnCount(out int count);
        [PreserveSig] int SetSortColumns(IntPtr columns, int count);
        [PreserveSig] int GetSortColumns(IntPtr columns, int count);
        [PreserveSig] int GetItem(int item, ref Guid riid, out IntPtr result);
        [PreserveSig] int GetVisibleItem(int start, [MarshalAs(UnmanagedType.Bool)] bool previous, out int item);
        [PreserveSig] int GetSelectedItem(int start, out int item);
        [PreserveSig] int GetSelection([MarshalAs(UnmanagedType.Bool)] bool noneImpliesFolder, out IntPtr items);
        [PreserveSig] int GetSelectionState(IntPtr pidl, out int flags);
        [PreserveSig] int InvokeVerbOnSelection(IntPtr verb);
        [PreserveSig] int SetViewModeAndIconSize(int viewMode, int imageSize);
        [PreserveSig] int GetViewModeAndIconSize(out int viewMode, out int imageSize);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }
}