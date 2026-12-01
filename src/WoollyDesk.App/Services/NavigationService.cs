namespace WoollyDesk.App.Services;

/// <summary>页面间导航（避免 ViewModel 互相引用）。</summary>
public sealed class NavigationService
{
    public event Action<string>? NavigationRequested;

    public void Navigate(string pageKey) => NavigationRequested?.Invoke(pageKey);
}