using Microsoft.Win32;

namespace ZvukPlayer.Services;

/// <summary>
/// User-Agent для запросов к API: маскируемся под установленный в системе Microsoft Edge.
/// Версию движка берём из WebView2 Runtime (идёт в комплекте с Windows 11 и совпадает
/// с мажорной версией Edge), запасной вариант — реестр, дальше — захардкоженная строка.
/// </summary>
public static class UserAgentHelper
{
    private const string Fallback =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/150.0.0.0 Safari/537.36 Edg/150.0.0.0";

    private static string? _cached;

    public static string GetEdgeUserAgent() => _cached ??= Build();

    private static string Build()
    {
        var major = GetWebView2Major() ?? GetRegistryEdgeMajor();
        return major == null
            ? Fallback
            : $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0";
    }

    private static string? GetWebView2Major()
    {
        try
        {
            var version = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
            return Version.TryParse(version, out var v) && v.Major > 0 ? v.Major.ToString() : null;
        }
        catch { return null; } // WebView2 Runtime не установлен
    }

    private static string? GetRegistryEdgeMajor()
    {
        try
        {
            // {56EB18F8-...} — AppId Microsoft Edge (stable) в EdgeUpdate.
            var version = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Edge\BLBeacon", "version", null) as string
                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\EdgeUpdate\Clients\{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}", "pv", null) as string
                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}", "pv", null) as string;
            return Version.TryParse(version, out var v) && v.Major > 0 ? v.Major.ToString() : null;
        }
        catch { return null; }
    }
}
