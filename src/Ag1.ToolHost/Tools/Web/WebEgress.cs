using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.ToolHost.Execution;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// The web tools' requests through the Host (plan revision 76, design notes C21): every one an
/// <c>egress.fetch</c> of the call's operation, which the Host checks, pins, records and answers.
/// </summary>
internal static class WebEgress
{
    private static readonly ErrorCode[] Refusals =
    [
        ErrorCodes.EgressNotInOperation, ErrorCodes.EgressOutsideOperation, ErrorCodes.EgressSchemeDenied, ErrorCodes.EgressAddressLiteral,
        ErrorCodes.EgressPrivateAddress, ErrorCodes.EgressNotAllowed, ErrorCodes.EgressLimitExceeded, ErrorCodes.EgressNameNotResolved,
        ErrorCodes.EgressConnectFailed, ErrorCodes.EgressTransferFailed, ErrorCodes.EgressRequestInvalid, ErrorCodes.EgressNameNotPublic,
    ];

    /// <summary>The channel of the call, or the refusal that a tool host without one gives.</summary>
    public static IEgressChannel ChannelOf(ToolContext context) =>
        context.Egress ?? throw new ToolException(ErrorCodes.EgressNotInOperation, "This tool host has no channel to the Host for web requests.");

    /// <summary>
    /// Makes one request; a refusal of the Host becomes the tool's failure with the Host's code, told in plain words that say what
    /// happened and what the user can change (2026-12-03: the model was told only <c>AG1-EGR-006: EgressNotAllowed</c>).
    /// </summary>
    public static async Task<(EgressFetchResultBody Result, byte[] Body)> FetchAsync(ToolContext context, string method, string address, IReadOnlyList<EgressHeaderBody> headers, int maxBytes, byte[]? body, CancellationToken cancellationToken)
    {
        var fetch = new EgressFetchBody(context.Operation, method, address, headers, maxBytes, body is null ? null : Convert.ToBase64String(body));
        EgressOutcome outcome = await ChannelOf(context).FetchAsync(fetch, cancellationToken).ConfigureAwait(false);
        if (outcome.Refusal is { } refusal)
        {
            ErrorCode code = Refusals.FirstOrDefault(known => string.Equals(known.Value, refusal.Code, StringComparison.Ordinal), ErrorCodes.EgressTransferFailed);
            throw new ToolException(code, Plain(code, HostOf(address)));
        }

        return (outcome.Result!, outcome.Body);
    }

    /// <summary>What a refusal of the Host means, in words a model can pass on to the user: what happened, and what can change it.</summary>
    internal static string Plain(ErrorCode code, string host)
    {
        string site = host.Length > 0 ? host : "the site";
        return code switch
        {
            _ when code == ErrorCodes.EgressNotAllowed =>
                $"This chat's access level does not let the web tools reach {site} without the user's yes. The user can approve the request when asked, or choose Standard or Full access for this chat.",
            _ when code == ErrorCodes.EgressPrivateAddress || code == ErrorCodes.EgressNameNotPublic =>
                $"{site} leads to this computer or a private network, which the web tools never reach. Use a public address.",
            _ when code == ErrorCodes.EgressNameNotResolved => $"No site named {site} could be found. Check the address for a typing mistake.",
            _ when code == ErrorCodes.EgressConnectFailed => $"{site} could not be reached over a secure connection. It may be down; try again later or use another source.",
            _ when code == ErrorCodes.EgressTransferFailed => $"{site} stopped answering, or the request took too long. Try again later or use another source.",
            _ when code == ErrorCodes.EgressLimitExceeded => "Too many web requests are under way in this chat at once. Wait for some to finish, then try again.",
            _ when code == ErrorCodes.EgressSchemeDenied => "Only https addresses on the usual port can be read. Use the https address of the page.",
            _ when code == ErrorCodes.EgressAddressLiteral => "A numeric IP address cannot be read. Use the site's name instead.",
            _ => "The web request could not be made from this call. Try the call again.",
        };
    }

    /// <summary>The value of a response header, or null.</summary>
    public static string? Header(EgressFetchResultBody result, string name) =>
        result.Headers.FirstOrDefault(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>
    /// The sources of a call, for the desktop's rows. No site's icon is fetched with them (audit of 2026-12-03): a client that shows
    /// one asks the Host for it with <c>site.icon</c>, so that the model's fetch reaches the page's site and nothing else.
    /// </summary>
    public static List<WebSource> Sources(IReadOnlyList<(string Address, string Title)> pages) =>
        [.. pages.Select(static page => new WebSource(page.Address, page.Title.Length > 0 ? page.Title : HostOf(page.Address), HostOf(page.Address)))];

    /// <summary>The host of a URL in lower case, or empty.</summary>
    public static string HostOf(string address) => Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ? uri.IdnHost.ToLowerInvariant() : string.Empty;

    /// <summary>A body as text: in the charset its <c>Content-Type</c> names, else in UTF-8, a byte order mark honoured.</summary>
    public static string Text(byte[] body, string? contentType)
    {
        ReadOnlySpan<byte> bytes = body;
        if (bytes.StartsWith((byte[])[0xEF, 0xBB, 0xBF]))
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        if (bytes.StartsWith((byte[])[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.StartsWith((byte[])[0xFE, 0xFF]))
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }

        string? charset = CharsetOf(contentType);
        return charset switch
        {
            "utf-16le" => Encoding.Unicode.GetString(bytes),
            "utf-16be" => Encoding.BigEndianUnicode.GetString(bytes),
            "latin1" => Encoding.Latin1.GetString(bytes),
            "windows-1252" => Windows1252(bytes),
            _ => Encoding.UTF8.GetString(bytes),
        };
    }

    /// <summary>The charset a <c>Content-Type</c> names, among those a page is read in; null for any other or none.</summary>
    internal static string? CharsetOf(string? contentType)
    {
        if (contentType is null)
        {
            return null;
        }

        foreach (string part in contentType.Split(';'))
        {
            string[] pair = part.Trim().Split('=', 2);
            if (pair.Length == 2 && pair[0].Trim().Equals("charset", StringComparison.OrdinalIgnoreCase))
            {
                return pair[1].Trim().Trim('"', '\'').ToLowerInvariant() switch
                {
                    "utf-8" or "utf8" => "utf-8",
                    "utf-16" or "utf-16le" => "utf-16le",
                    "utf-16be" => "utf-16be",
                    "iso-8859-1" or "latin1" or "us-ascii" or "ascii" => "latin1",
                    "windows-1252" or "cp1252" => "windows-1252",
                    _ => null,
                };
            }
        }

        return null;
    }

    /// <summary>Windows-1252: Latin-1 but for the 27 characters it puts in 0x80 to 0x9F.</summary>
    private static string Windows1252(ReadOnlySpan<byte> bytes)
    {
        const string High = "€�‚ƒ„…†‡ˆ‰Š‹Œ�Ž�"
            + "�‘’“”•–—˜™š›œ�žŸ";
        var text = new StringBuilder(bytes.Length);
        foreach (byte value in bytes)
        {
            text.Append(value is >= 0x80 and <= 0x9F ? High[value - 0x80] : (char)value);
        }

        return text.ToString();
    }
}
