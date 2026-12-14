using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Tools.Web;

namespace Ag1.Host.Web;

/// <summary>
/// The sites' icons a client shows beside web sources (audit of 2026-12-03; from the sites themselves since the evening of
/// 2026-12-03): fetched only when a client asks, never as a side effect of the model's <c>web_fetch</c> or <c>web_search</c>. By
/// default each is asked of the site itself (its <c>/favicon.ico</c>, then the icons its home page names), so no third party learns
/// which sites the user reads; DuckDuckGo's icon service is asked only when the user chose it in Settings, and nothing when the user
/// chose no icons. Every request goes through the Host's egress to a public address of that one origin, the body bounded; the image
/// is decoded here in managed code (PNG and ICO) and kept in <c>site-icons</c> in the data folder: a found icon for thirty days, a
/// site without one for a day. An offline Host asks nobody. Two asks for one site at once make one request.
/// </summary>
internal sealed class SiteIcons
{
    /// <summary>The icon service's origin, asked only when the user chose it.</summary>
    public const string Origin = "https://icons.duckduckgo.com";

    /// <summary>How long a found icon is kept.</summary>
    public static readonly TimeSpan Found = TimeSpan.FromDays(30);

    /// <summary>How long it is remembered that a site has no icon.</summary>
    public static readonly TimeSpan Missing = TimeSpan.FromDays(1);

    private readonly IEgressClient _egress;
    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly bool _offline;
    private readonly Func<string> _source;
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _asking = new(StringComparer.Ordinal);

    /// <summary>Icons fetched through <paramref name="egress"/>, from where <paramref name="source"/> says, and kept under <paramref name="dataDirectory"/>.</summary>
    public SiteIcons(IEgressClient egress, string dataDirectory, TimeProvider time, bool offline, Func<string>? source = null)
    {
        _egress = egress;
        _folder = Path.Combine(dataDirectory, "site-icons");
        _time = time;
        _offline = offline;
        _source = source ?? (static () => WebIconSources.Site);
    }

    /// <summary>The icon of <paramref name="host"/>, or none.</summary>
    /// <exception cref="MalformedValueException">The host is not a public name.</exception>
    public async Task<SiteIconResultBody> ReadAsync(string host, CancellationToken cancellationToken)
    {
        string name = Checked(host);
        if (Cached(name) is { } kept)
        {
            return new SiteIconResultBody(name, kept.Length == 0 ? null : Convert.ToBase64String(kept));
        }

        if (_offline || string.Equals(_source(), WebIconSources.None, StringComparison.Ordinal))
        {
            return new SiteIconResultBody(name);
        }

        Lazy<Task<byte[]?>> asking = _asking.GetOrAdd(name, key => new Lazy<Task<byte[]?>>(() => FetchAsync(key)));
        try
        {
            byte[]? icon = await asking.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new SiteIconResultBody(name, icon is { Length: > 0 } ? Convert.ToBase64String(icon) : null);
        }
        finally
        {
            if (asking.Value.IsCompleted)
            {
                _asking.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]?>>>(name, asking));
            }
        }
    }

    /// <summary>A host as asked: one public name, in lower case.</summary>
    internal static string Checked(string host)
    {
        string name = (host ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
        bool named = name.Length is > 0 and <= 253 && name.Contains('.', StringComparison.Ordinal) && Uri.CheckHostName(name) == UriHostNameType.Dns
            && EgressDestination.TryParse("https://" + name + "/", out EgressDestination destination) && destination.Refusal() is null;
        return named ? name : throw new MalformedValueException(ErrorCodes.TextMalformed, "A site is named by its public host name, such as docs.example.org.");
    }

    /// <summary>The kept icon, empty for a site kept as having none; null when nothing is kept or what is kept is too old.</summary>
    private byte[]? Cached(string name)
    {
        string path = PathOf(name);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return null;
            }

            TimeSpan age = _time.GetUtcNow() - new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            byte[] kept = File.ReadAllBytes(path);
            bool fresh = age >= TimeSpan.Zero && age < (kept.Length == 0 ? Missing : Found);
            return fresh && kept.Length is 0 or Tools.Data.WebIcon.Bytes ? kept : null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks for the icon once, where the user's choice says: the site itself (its <c>/favicon.ico</c>, then the icons its home page
    /// names), or DuckDuckGo's icon service. A site without an icon is kept as such; a failure to reach anything is not kept.
    /// </summary>
    private async Task<byte[]?> FetchAsync(string name)
    {
        byte[]? icon;
        bool reached;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15), _time);
            (icon, reached) = string.Equals(_source(), WebIconSources.Service, StringComparison.Ordinal)
                ? await ImageAsync(new Uri(Origin + "/ip3/" + name + ".ico"), limit.Token).ConfigureAwait(false)
                : await FromSiteAsync(name, limit.Token).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException or OperationCanceledException)
        {
            return null;
        }

        if (!reached)
        {
            return null;
        }

        Keep(name, icon ?? []);
        return icon;
    }

    /// <summary>The site's own icon: <c>/favicon.ico</c>, else the first icon its home page names that can be read.</summary>
    private async Task<(byte[]? Icon, bool Reached)> FromSiteAsync(string name, CancellationToken cancellationToken)
    {
        var home = new Uri("https://" + name + "/");
        (byte[]? icon, bool reached) = await ImageAsync(new Uri(home, "/favicon.ico"), cancellationToken).ConfigureAwait(false);
        if (icon is not null)
        {
            return (icon, true);
        }

        (byte[]? page, bool pageReached) = await GetAsync(home, "text/html", SiteIconLinks.MaxPageBytes, cancellationToken).ConfigureAwait(false);
        reached |= pageReached;
        foreach (Uri link in page is null ? [] : SiteIconLinks.Read(System.Text.Encoding.UTF8.GetString(page), home))
        {
            (icon, _) = await ImageAsync(link, cancellationToken).ConfigureAwait(false);
            if (icon is not null)
            {
                return (icon, true);
            }
        }

        return (null, reached);
    }

    /// <summary>An image decoded, and whether its site answered at all.</summary>
    private async Task<(byte[]? Icon, bool Reached)> ImageAsync(Uri address, CancellationToken cancellationToken)
    {
        (byte[]? body, bool reached) = await GetAsync(address, "image/*", SiteIcon.MaxBytes, cancellationToken).ConfigureAwait(false);
        return (body is null ? null : SiteIcon.Decode(body), reached);
    }

    /// <summary>A GET through the Host's egress to <paramref name="address"/>'s origin alone: the body when it is a 200 of at most <paramref name="maxBytes"/>.</summary>
    private async Task<(byte[]? Body, bool Reached)> GetAsync(Uri address, string accept, int maxBytes, CancellationToken cancellationToken)
    {
        if (!string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) || EgressDestination.OriginOf(address.AbsoluteUri) is not { } origin)
        {
            return (null, false);
        }

        try
        {
            var request = new EgressRequest("GET", address, [new("Accept", accept)], [], null, new EgressScope([origin], Local: false));
            EgressResponse response = await _egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                (byte[] body, bool whole) = await ReadAsync(response.Body, maxBytes, cancellationToken).ConfigureAwait(false);
                return (response.Status == 200 && whole ? body : null, true);
            }
        }
        catch (Ag1Exception)
        {
            // Refused or not reached: this address gives no icon.
            return (null, false);
        }
    }

    /// <summary>The body, at most <paramref name="maxBytes"/>, and whether that was all of it.</summary>
    private static async Task<(byte[] Body, bool Whole)> ReadAsync(Stream body, int maxBytes, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (kept.Length + read > maxBytes)
            {
                return ([], false);
            }

            await kept.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return (kept.ToArray(), true);
    }

    private void Keep(string name, byte[] icon)
    {
        try
        {
            _ = Directory.CreateDirectory(_folder);
            string path = PathOf(name);
            File.WriteAllBytes(path + ".new", icon);
            File.Move(path + ".new", path, overwrite: true);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // Not kept: the next ask fetches it again.
        }
    }

    /// <summary>Where a site's icon is kept: by its name and where icons come from, so that a change of the choice asks again.</summary>
    private string PathOf(string name) => Path.Combine(_folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(_source() + "|" + name))) + ".icon");
}
