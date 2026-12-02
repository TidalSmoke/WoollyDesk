using System.Diagnostics;

namespace WoollyDesk.App.Services;

/// <summary>只允许打开 GitHub 的 HTTPS 页面，避免把发布源返回的任意地址交给系统浏览器。</summary>
public static class UpdateLinkLauncher
{
    public static bool TryOpen(string? url, out string? error)
    {
        error = null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.UserInfo.Length != 0)
        {
            error = "更新链接不是受信任的 GitHub 地址。";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = "无法打开浏览器：" + ex.Message;
            return false;
        }
    }
}