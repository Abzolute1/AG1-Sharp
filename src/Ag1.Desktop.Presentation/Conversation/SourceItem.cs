using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A web page a call drew on, as the desktop shows it (plan revision 76, design notes C21): its title,
/// its host and its site's icon, all from the Host. Its text is the web's and never trusted.
/// </summary>
/// <param name="Address">The page's URL.</param>
/// <param name="Title">Its title.</param>
/// <param name="Host">Its host.</param>
/// <param name="Pixels">Its site's icon as <see cref="IconSize"/> square premultiplied BGRA; empty when there is none.</param>
public sealed record SourceItem(string Address, string Title, string Host, ReadOnlyMemory<byte> Pixels)
{
    /// <summary>The width and height of an icon's pixels.</summary>
    public const int IconSize = 32;

    /// <summary>Whether the site has an icon to show.</summary>
    public bool HasIcon => !Pixels.IsEmpty;

    /// <summary>The host as shown: without a leading <c>www.</c>.</summary>
    public string ShownHost => Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? Host[4..] : Host;

    /// <summary>The letter shown for a site without an icon.</summary>
    public string Initial => ShownHost.Length > 0 && char.IsLetterOrDigit(ShownHost[0]) ? ShownHost[..1].ToUpper(CultureInfo.CurrentCulture) : "?";

    /// <summary>Whether the page can be opened in the browser: only <c>https</c> and <c>http</c> pages are.</summary>
    public bool CanOpen => Uri.TryCreate(Address, UriKind.Absolute, out Uri? uri) && uri.Scheme is "https" or "http";

    /// <summary>What a screen reader says for the card.</summary>
    public string AccessibleName => Title.Length > 0 && !string.Equals(Title, Host, StringComparison.Ordinal) ? $"{Title}, {ShownHost}" : ShownHost;

    /// <summary>A source from what the Host sent: an icon of the wrong size, or not base64, is no icon.</summary>
    public static SourceItem From(string address, string title, string host, string? icon)
    {
        ReadOnlyMemory<byte> pixels = ReadOnlyMemory<byte>.Empty;
        if (icon is { Length: > 0 })
        {
            byte[] decoded = new byte[(icon.Length / 4 * 3) + 3];
            pixels = Convert.TryFromBase64String(icon, decoded, out int written) && written == IconSize * IconSize * 4 ? decoded.AsMemory(0, written) : ReadOnlyMemory<byte>.Empty;
        }

        return new SourceItem(address, title, host, pixels);
    }

    /// <summary>How many sources a row names, for example <c>4 sources</c>.</summary>
    public static string Count(int sources) => sources == 1 ? "1 source" : string.Create(CultureInfo.CurrentCulture, $"{sources} sources");
}
