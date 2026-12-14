using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// <c>web_fetch {url, offset?}</c> (plan revision 76, design notes C21; reading of 2026-12-03): a GET through the
/// Host, its redirects followed by hand within the URL's origin, at most five; one to another origin said, not followed. HTML is read
/// into Markdown (its main text, the page's furniture left out) with its title, its site's name and its date; a PDF's text where it is
/// cheap to read; plain text as it is. The text is paged at <see cref="ToolLimits.WebPageChars"/> characters. A failure says in plain
/// words what happened: blocked, needs a sign-in, not found, needs a browser, not text, too large, timed out.
/// </summary>
internal sealed class WebFetchTool : ITool
{
    /// <summary>The most bytes of a page read.</summary>
    public const int MaxPageBytes = 1_000_000;

    /// <summary>The most redirects followed.</summary>
    public const int MaxRedirects = 5;

    private static readonly string[] BinaryPrefixes = ["image/", "audio/", "video/", "font/", "application/octet-stream", "application/zip", "application/x-", "application/vnd."];
    private static readonly EgressHeaderBody[] Headers = [new("Accept", "text/html, application/xhtml+xml, application/pdf;q=0.9, text/plain;q=0.8, */*;q=0.1")];

    public string Name => ToolNames.WebFetch;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        WebFetchArguments call = ToolJson.ReadArguments<WebFetchArguments>(arguments.Span);
        WebEgress.ChannelOf(context);
        var asked = new Uri(call.Address, UriKind.Absolute);
        string origin = EgressDestination.OriginOf(call.Address) ?? string.Empty;
        Uri current = asked;
        for (int hop = 0; ; hop++)
        {
            (EgressFetchResultBody result, byte[] body) = await WebEgress.FetchAsync(context, "GET", current.AbsoluteUri, Headers, MaxPageBytes, null, cancellationToken).ConfigureAwait(false);
            if (result.Status is >= 300 and < 400 && WebEgress.Header(result, "Location") is { } location)
            {
                if (!Uri.TryCreate(current, location, out Uri? next))
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, $"{current.Host} answered with a redirect that leads nowhere. Try another source.");
                }

                if (!string.Equals(EgressDestination.OriginOf(next.AbsoluteUri), origin, StringComparison.Ordinal))
                {
                    return ToolOutcome.Read(new WebFetchData(call.Address, current.AbsoluteUri, string.Empty, string.Empty, 0, 0, [], next.AbsoluteUri));
                }

                if (hop == MaxRedirects)
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, string.Create(CultureInfo.InvariantCulture, $"{current.Host} redirected more than {MaxRedirects} times, so the page was not read. Try another source."));
                }

                current = next;
                continue;
            }

            if (result.Status is < 200 or >= 300)
            {
                throw new ToolException(ErrorCodes.WebPageRefused, Refused(result.Status, current.Host));
            }

            return ToolOutcome.Read(Read(call, current, result, body));
        }
    }

    /// <summary>Why a site's answer is not a page, in words a model can pass on.</summary>
    internal static string Refused(int status, string host) => status switch
    {
        401 or 407 => $"{host} asks for a sign-in to show this page, which web_fetch cannot give. Try another source.",
        403 => $"{host} refused to show this page to an automated reader (HTTP 403). Try another source.",
        404 or 410 => $"{host} has no page at this address (HTTP {status}). Check the URL, or search for the page again.",
        429 => $"{host} is limiting how often it is asked (HTTP 429). Try again in a few minutes, or use another source.",
        451 => $"{host} may not show this page here, for legal reasons (HTTP 451). Try another source.",
        >= 500 => $"{host} had an error of its own (HTTP {status}). Try again later, or use another source.",
        _ => $"{host} answered HTTP {status} instead of the page. Try another source.",
    };

    /// <summary>The page's text: HTML, PDF or plain text, its first part when it was larger than <see cref="MaxPageBytes"/>.</summary>
    private static WebFetchData Read(WebFetchArguments call, Uri current, EgressFetchResultBody result, byte[] body)
    {
        string? type = WebEgress.Header(result, "Content-Type");
        string media = type?.Split(';')[0].Trim().ToLowerInvariant() ?? string.Empty;
        string? note = result.Truncated ? "The page is larger than 1 MB; only its first part was read." : null;
        (string title, string page, string? site, string? published) = (string.Empty, string.Empty, null, null);
        if (media is "application/pdf" || PdfText.IsPdf(body))
        {
            page = (result.Truncated ? null : PdfText.Read(body))
                ?? throw new ToolException(ErrorCodes.WebPageNotText, result.Truncated
                    ? "The PDF is larger than 1 MB, so its text could not be read. Look for an HTML version of the document."
                    : "The text of this PDF could not be read here (it is scanned, or its fonts hide the text). Look for an HTML version of the document.");
            note = "The text of a PDF; its layout, tables and pictures are not kept.";
        }
        else if (BinaryPrefixes.Any(prefix => media.StartsWith(prefix, StringComparison.Ordinal)) && !media.Contains("xml", StringComparison.Ordinal) && !media.Contains("json", StringComparison.Ordinal))
        {
            throw new ToolException(ErrorCodes.WebPageNotText, $"The page is {media}, not text; web_fetch reads web pages, PDFs and text only.");
        }
        else
        {
            string text = WebEgress.Text(body, type);
            bool html = media is "text/html" or "application/xhtml+xml" || (media.Length == 0 && LooksLikeHtml(text));
            if (html)
            {
                PageReader.PageText read = PageReader.ReadPage(text, current);
                if (PageChecks.Challenge(read.Title, read.Text, text) is { } check)
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, check.Replace("{site}", current.Host, StringComparison.Ordinal));
                }

                (title, page, site, published) = (read.Title, read.Text, read.Site, read.Published);
            }
            else
            {
                page = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
            }
        }

        int offset = Math.Min(call.Offset ?? 0, page.Length);
        List<WebSource> sources = WebEgress.Sources([(current.AbsoluteUri, title)]);
        return new WebFetchData(call.Address, current.AbsoluteUri, title, Page(page, offset), call.Offset ?? 0, page.Length, sources, Site: site, Published: published, Note: note);
    }

    /// <summary>At most one page of the text from <paramref name="offset"/>, ended at a line break near its end when there is one, never inside a surrogate pair.</summary>
    internal static string Page(string text, int offset)
    {
        int end = Math.Min(text.Length, offset + ToolLimits.WebPageChars);
        if (end < text.Length)
        {
            int lineBreak = text.LastIndexOf('\n', end - 1, Math.Min(500, end - offset));
            if (lineBreak > offset)
            {
                end = lineBreak + 1;
            }
            else if (char.IsHighSurrogate(text[end - 1]))
            {
                end--;
            }
        }

        return text[offset..end];
    }

    private static bool LooksLikeHtml(string text)
    {
        string start = text.Length <= 512 ? text : text[..512];
        return start.Contains("<html", StringComparison.OrdinalIgnoreCase) || start.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase);
    }
}
