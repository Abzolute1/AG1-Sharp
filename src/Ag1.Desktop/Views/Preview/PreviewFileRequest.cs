using Ag1.Contracts.Ipc;
using Microsoft.Web.WebView2.Core;

namespace Ag1.Desktop.Views.Preview;

/// <summary>Prepare one request already identified as belonging to this preview's workspace file server.</summary>
internal static class PreviewFileRequest
{
    internal static void Prepare(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args, Uri address, string key, Action<Action> safely)
    {
        CoreWebView2HttpRequestHeaders headers = args.Request.Headers;
        headers.SetHeader(PreviewMethods.KeyHeader, key);
        if (headers.Contains(PreviewMethods.DefaultIconHeader))
        {
            headers.RemoveHeader(PreviewMethods.DefaultIconHeader);
        }

        // WebView2 requests /favicon.ico even for an ordinary page without a link element.
        // An image, navigation, fetch or script at the same address is a real page request.
        if (args.ResourceContext == CoreWebView2WebResourceContext.Other &&
            address.PathAndQuery is "/favicon.ico" && args.Request.Method is "GET")
        {
            _ = MarkOptionalAsync(core, headers, args.GetDeferral(), safely);
        }
    }

    private static async Task MarkOptionalAsync(CoreWebView2 core, CoreWebView2HttpRequestHeaders headers, Windows.Foundation.Deferral deferral, Action<Action> safely)
    {
        try
        {
            const string probe = "document.querySelector('link[rel~=icon i]') === null";
            string result = await core.ExecuteScriptAsync(probe).AsTask().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            if (result is "true")
            {
                headers.SetHeader(PreviewMethods.DefaultIconHeader, "1");
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // If the page navigated, closed or stopped responding, preserve the ordinary response.
            Faults.Record(error, "preview");
        }
        finally
        {
            safely(deferral.Complete);
        }
    }
}
