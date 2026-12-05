using System.IO;
using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WindowsTaskManagerPro.Helpers;

public static class WebViewHelper
{
    private static CoreWebView2Environment? _sharedEnvironment;
    private static readonly SemaphoreSlim _envLock = new(1, 1);

    public static async Task<bool> InitializeAsync(WebView2 webView, string embeddedResourceSuffix)
    {
        try
        {
            await _envLock.WaitAsync();
            try
            {
                if (_sharedEnvironment == null)
                {
                    var userDataDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "WindowsTaskManagerPro",
                        "WebView2");
                    Directory.CreateDirectory(userDataDir);
                    _sharedEnvironment = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                }
            }
            finally
            {
                _envLock.Release();
            }

            await webView.EnsureCoreWebView2Async(_sharedEnvironment);

            webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            webView.CoreWebView2.Settings.IsZoomControlEnabled = false;

            var html = ReadEmbeddedHtml(embeddedResourceSuffix);
            webView.NavigateToString(html);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ReadEmbeddedHtml(string suffix)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

        if (resName == null)
            return "<html><body style='background:#0b1120;color:#fff;font-family:Segoe UI'>Recurso WebUI não encontrado.</body></html>";

        using var stream = asm.GetManifestResourceStream(resName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
