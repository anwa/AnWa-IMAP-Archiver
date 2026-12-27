using System.Diagnostics;

using AnWaImapArchiver.Core.Services;

using Microsoft.Web.WebView2.Core;

namespace AnWaImapArchiver.Services;

/// <summary>WebView2 environment of the mail view, with its data folder in the per-user data folder.</summary>
internal static class WebViewSupport
{
    private static Task<CoreWebView2Environment>? s_environment;

    /// <summary>The environment, created on first use.</summary>
    public static Task<CoreWebView2Environment> GetEnvironmentAsync(IUserDataLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return s_environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(location.DirectoryPath, "WebView2"));
    }

    /// <summary>Forgets a failed environment so that the next attempt starts again.</summary>
    public static void ResetEnvironment() => s_environment = null;

    /// <summary>Opens a web or mail link in the default application; other schemes are ignored.</summary>
    public static void OpenExternal(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.Scheme is ("https" or "http" or "mailto"))
        {
            using Process? process = Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true });
        }
    }
}
