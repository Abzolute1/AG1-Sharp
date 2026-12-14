using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Tools.Web;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The logos of the MCP directory's rows (D-P8-56, the owner's "you're not using the real icons for the servers"): asked by a client
/// for a row it shows, never for the whole directory. Each is looked for in order: an icon the server's record names (one drawn for the
/// window's colour scheme first; at most two tried), the avatar of the GitHub account behind it, its website's icon through
/// <see cref="Web.SiteIcons"/> (which follows the user's choice of where sites' icons come from); else none, and the client shows its
/// initials. Every request goes through the Host's egress to one public https origin, no redirect followed, within
/// <see cref="RequestLimit"/> and <see cref="MaxBytes"/>. The bytes are untrusted: PNG and icon files are decoded here in managed code
/// into <see cref="Side"/> square BGRA; SVG is never fetched or drawn (WinUI's renderer would ignore scripts and remote references, but
/// it would decode the base64 images an SVG may hold in the desktop, which never decodes an image from the network), nor are JPEG and
/// WebP, which have no managed decoder here; a row with only those falls through to the next step. A logo found is kept in
/// <c>mcp-icons</c> for thirty days, "none found" for a week, and a step that could not be reached is not kept but not asked again
/// within ten minutes; the folder holds at most <see cref="MaxFiles"/> files, the oldest let go first. Offline, or with icons turned
/// off, nothing is asked.
/// </summary>
internal sealed class CatalogIcons
{
    /// <summary>The side of a logo as a client receives it, in pixels: twice the row's tile.</summary>
    public const int Side = 64;

    /// <summary>The most bytes of an image read.</summary>
    public const int MaxBytes = 512 * 1024;

    /// <summary>The longest side of an image decoded.</summary>
    public const int MaxSourceSide = 1024;

    /// <summary>The most logos and misses kept on disk.</summary>
    public const int MaxFiles = 3_000;

    /// <summary>The most logos looked for at once.</summary>
    public const int MostAtOnce = 6;

    /// <summary>How long one request may take.</summary>
    public static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(10);

    /// <summary>How long a found logo is kept.</summary>
    public static readonly TimeSpan Found = TimeSpan.FromDays(30);

    /// <summary>How long it is remembered that a server has no logo to be found.</summary>
    public static readonly TimeSpan Missing = TimeSpan.FromDays(7);

    /// <summary>How long a server whose logo could not be reached is not asked again.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);

    /// <summary>The GitHub host of accounts' avatars.</summary>
    public const string Avatars = "https://avatars.githubusercontent.com";

    private readonly IEgressClient _egress;
    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly bool _offline;
    private readonly Func<string> _choice;
    private readonly Func<string, CancellationToken, Task<byte[]?>> _site;
    private readonly ConcurrentDictionary<string, Lazy<Task<Logo?>>> _asking = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _unreached = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly Queue<TaskCompletionSource> _waiting = new();
    private int _free = MostAtOnce;
    private int _kept;

    /// <summary>
    /// Logos fetched through <paramref name="egress"/> and kept under <paramref name="dataDirectory"/>; <paramref name="choice"/> is where
    /// the user wants sites' icons from (none turns these off too), and <paramref name="site"/> a website's icon as 32 square BGRA, or null.
    /// </summary>
    public CatalogIcons(IEgressClient egress, string dataDirectory, TimeProvider time, bool offline, Func<string> choice, Func<string, CancellationToken, Task<byte[]?>> site)
    {
        _egress = egress;
        _folder = Path.Combine(dataDirectory, "mcp-icons");
        _time = time;
        _offline = offline;
        _choice = choice;
        _site = site;
    }

    /// <summary>The logo of <paramref name="entry"/> for a window of <paramref name="theme"/>, or none.</summary>
    public async Task<McpCatalogIconResultBody> ReadAsync(CatalogEntry entry, string? theme, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string scheme = theme is McpCatalogThemes.Light ? McpCatalogThemes.Light : McpCatalogThemes.Dark;
        string key = KeyOf(entry, scheme);
        if (Cached(key) is { } kept)
        {
            return Answer(entry, kept);
        }

        if (_offline || string.Equals(_choice(), WebIconSources.None, StringComparison.Ordinal)
            || (_unreached.TryGetValue(key, out DateTimeOffset since) && _time.GetUtcNow() - since < Quiet))
        {
            return new McpCatalogIconResultBody(entry.Id);
        }

        Lazy<Task<Logo?>> asking = _asking.GetOrAdd(key, _ => new Lazy<Task<Logo?>>(() => FindAsync(entry, scheme, key)));
        try
        {
            return Answer(entry, await asking.Value.WaitAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            if (asking.Value.IsCompleted)
            {
                _asking.TryRemove(new KeyValuePair<string, Lazy<Task<Logo?>>>(key, asking));
            }
        }
    }

    private async Task<Logo?> FindAsync(CatalogEntry entry, string theme, string key)
    {
        await EnterAsync().ConfigureAwait(false);
        try
        {
            bool answered = false;
            foreach (CatalogIcon icon in CatalogLogoSources.Candidates(entry, theme, Side))
            {
                (byte[]? pixels, bool reached) = await ImageAsync(icon.Source).ConfigureAwait(false);
                answered |= reached;
                if (pixels is not null)
                {
                    return Keep(key, new Logo(pixels, Side, "record"));
                }
            }

            if (entry.GitHubOwner is { } owner)
            {
                (byte[]? pixels, bool reached) = await ImageAsync(new Uri(Avatars + "/" + owner + "?s=" + Side.ToString(System.Globalization.CultureInfo.InvariantCulture))).ConfigureAwait(false);
                answered |= reached;
                if (pixels is not null)
                {
                    return Keep(key, new Logo(pixels, Side, "github"));
                }
            }

            if (CatalogLogoSources.SiteOf(entry) is { } host && await SiteAsync(host).ConfigureAwait(false) is { Length: Tools.Data.WebIcon.Bytes } favicon)
            {
                return Keep(key, new Logo(favicon, Tools.Data.WebIcon.Size, "site"));
            }

            if (answered || CatalogLogoSources.SiteOf(entry) is not null)
            {
                Keep(key, null);
            }
            else
            {
                _unreached[key] = _time.GetUtcNow();
            }

            return null;
        }
        finally
        {
            Leave();
        }
    }

    /// <summary>Waits for one of <see cref="MostAtOnce"/> places to look for a logo.</summary>
    private Task EnterAsync()
    {
        lock (_gate)
        {
            if (_free > 0)
            {
                _free--;
                return Task.CompletedTask;
            }

            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Enqueue(waiting);
            return waiting.Task;
        }
    }

    /// <summary>Gives a place to the next that waits, or back.</summary>
    private void Leave()
    {
        TaskCompletionSource? next;
        lock (_gate)
        {
            if (!_waiting.TryDequeue(out next))
            {
                _free++;
            }
        }

        next?.SetResult();
    }

    private async Task<byte[]?> SiteAsync(string host)
    {
        try
        {
            using var limit = new CancellationTokenSource(RequestLimit * 3, _time);
            return await _site(host, limit.Token).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>One image through the Host's egress to its origin alone, decoded: its pixels, and whether its host answered at all.</summary>
    private async Task<(byte[]? Pixels, bool Reached)> ImageAsync(Uri address)
    {
        if (!string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) || EgressDestination.OriginOf(address.AbsoluteUri) is not { } origin
            || !EgressDestination.TryParse(origin, out EgressDestination destination) || destination.Refusal() is not null)
        {
            return (null, false);
        }

        try
        {
            using var limit = new CancellationTokenSource(RequestLimit, _time);
            var request = new EgressRequest("GET", address, [new("Accept", "image/png,image/x-icon;q=0.9")], [], null, new EgressScope([origin], Local: false));
            EgressResponse response = await _egress.SendAsync(request, limit.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                byte[]? body = response.Status == 200 ? await BodyAsync(response.Body, limit.Token).ConfigureAwait(false) : null;
                return (body is null ? null : SiteIcon.Decode(body, Side, MaxBytes, MaxSourceSide), true);
            }
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException or OperationCanceledException)
        {
            // Refused, not reached or too slow: this address gives no logo.
            return (null, false);
        }
    }

    /// <summary>The body when it is at most <see cref="MaxBytes"/>; null when longer.</summary>
    private static async Task<byte[]?> BodyAsync(Stream body, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (kept.Length + read > MaxBytes)
            {
                return null;
            }

            await kept.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return kept.ToArray();
    }

    private static McpCatalogIconResultBody Answer(CatalogEntry entry, Logo? logo) =>
        logo is null || logo.Pixels.Length == 0 ? new McpCatalogIconResultBody(entry.Id) : new McpCatalogIconResultBody(entry.Id, Convert.ToBase64String(logo.Pixels), logo.Size, logo.From);

    /// <summary>
    /// The kept logo, or a kept miss as an empty logo; null when nothing is kept or it is too old. A file is one byte of where it came from
    /// and one of its side, then its pixels; an empty file is a miss.
    /// </summary>
    private Logo? Cached(string key)
    {
        string path = PathOf(key);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 2 + (Side * Side * 4))
            {
                return null;
            }

            TimeSpan age = _time.GetUtcNow() - new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            byte[] kept = File.ReadAllBytes(path);
            if (age < TimeSpan.Zero || age >= (kept.Length == 0 ? Missing : Found))
            {
                return null;
            }

            if (kept.Length == 0)
            {
                return Logo.None;
            }

            string? from = kept[0] switch { 1 => "record", 2 => "github", 3 => "site", _ => null };
            int side = kept[1];
            return from is not null && side is > 0 and <= Side && kept.Length == 2 + (side * side * 4) ? new Logo(kept[2..], side, from) : null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private Logo? Keep(string key, Logo? logo)
    {
        try
        {
            _ = Directory.CreateDirectory(_folder);
            string path = PathOf(key);
            byte[] bytes = logo is null ? [] : [(byte)(logo.From switch { "record" => 1, "github" => 2, _ => 3 }), (byte)logo.Size, .. logo.Pixels];
            File.WriteAllBytes(path + ".new", bytes);
            File.Move(path + ".new", path, overwrite: true);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
            if (Interlocked.Increment(ref _kept) % 50 == 1)
            {
                Trim();
            }
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // Not kept: the next ask looks again.
        }

        return logo;
    }

    /// <summary>Lets the oldest files go while the folder holds more than <see cref="MaxFiles"/>.</summary>
    internal void Trim()
    {
        FileInfo[] files = new DirectoryInfo(_folder).GetFiles("*.logo");
        if (files.Length <= MaxFiles)
        {
            return;
        }

        foreach (FileInfo old in files.OrderBy(static file => file.LastWriteTimeUtc).Take(files.Length - MaxFiles))
        {
            try
            {
                old.Delete();
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
            {
                // Let go next time.
            }
        }
    }

    /// <summary>
    /// A logo's key: the entry, the colour scheme, where icons come from, and the record's icons, repository and website, so that a record
    /// that names another icon is looked at again.
    /// </summary>
    private string KeyOf(CatalogEntry entry, string theme) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
        '\n',
        [entry.Id.ToLowerInvariant(), theme, _choice(), entry.Repository ?? string.Empty, entry.Website ?? string.Empty, .. entry.Icons.Select(static icon => icon.Source.AbsoluteUri)]))));

    private string PathOf(string key) => Path.Combine(_folder, key + ".logo");

    /// <summary>A logo's pixels, side and source; <see cref="None"/> is a kept miss.</summary>
    private sealed record Logo(byte[] Pixels, int Size, string From)
    {
        public static readonly Logo None = new([], 0, string.Empty);
    }
}
