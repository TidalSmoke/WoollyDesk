using System.Windows;
using CommunityToolkit.Mvvm.Input;

namespace WoollyDesk.App.Services;

/// <summary>按需打开一个独立小窗。主窗口最小化时仍可使用，应用退出时一起关闭。</summary>
public sealed partial class DesktopWidget(string title, string glyph, Func<Window> createWindow)
{
    private Window? _window;

    public string Title { get; } = title;
    public string Glyph { get; } = glyph;

    [RelayCommand]
    private void Open()
    {
        if (_window is null)
        {
            _window = createWindow();
            _window.Closed += (_, _) => _window = null;
            _window.Show();
            return;
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }
}
