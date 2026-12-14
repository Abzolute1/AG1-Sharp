using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The sites of a conversation's web steps (2026-12-03, the live site icons the owner loves): each site's icon, asked of the Host
/// (<c>site.icon</c>) once, the first time a row shows the site, at most <see cref="MostAtOnce"/> at a time, and kept for the
/// conversation; and the sites the running web step contacts, in the order the Host's <c>web.site</c> events tell them. Every change
/// is made on the UI thread and then <see cref="Changed"/> is raised, so that rows redraw their marks as icons arrive one by one. A
/// site whose icon did not come keeps its letter. Nothing here decodes an image: the pixels are the Host's.
/// </summary>
internal sealed class SiteMarks
{
    /// <summary>The most icons asked for at once.</summary>
    public const int MostAtOnce = 4;

    /// <summary>The most sites of a running step kept.</summary>
    public const int MostLive = 16;

    private readonly Func<string, CancellationToken, Task<string?>> _ask;
    private readonly IUiDispatcher _ui;
    private readonly Lock _gate = new();
    private readonly Queue<string> _waiting = new();
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Host, string State)> _live = [];
    private int _asking;

    /// <summary>Marks whose icons are asked of the Host with <paramref name="ask"/> (the host's icon in base64, or null), changed on <paramref name="ui"/>.</summary>
    public SiteMarks(Func<string, CancellationToken, Task<string?>> ask, IUiDispatcher ui)
    {
        _ask = ask;
        _ui = ui;
    }

    /// <summary>Raised on the UI thread when an icon arrived or the running step contacted a site.</summary>
    public event EventHandler? Changed;

    /// <summary>Marks over a connection to the Host.</summary>
    public static SiteMarks Over(HostConnection connection, IUiDispatcher ui) =>
        new(async (host, cancellationToken) => (await connection.CallAsync<SiteIconBody, SiteIconResultBody>(SiteIconMethods.Read, new SiteIconBody(host), cancellationToken).ConfigureAwait(false)).Icon, ui);

    /// <summary>The sites the running web step contacted, in order, each once with its latest state.</summary>
    public IReadOnlyList<(string Host, string State)> Live => _live;

    /// <summary>A web step started: the sites of the one before are let go.</summary>
    public void Started()
    {
        if (_live.Count > 0)
        {
            _live.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The running web step contacted <paramref name="host"/>, or its contact ended (<c>web.site</c>); on the UI thread.</summary>
    public void Contact(string host, string state)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        int at = _live.FindIndex(site => string.Equals(site.Host, host, StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
        {
            _live[at] = (_live[at].Host, state);
        }
        else if (_live.Count < MostLive)
        {
            _live.Add((host, state));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The site as a mark: its icon when it has arrived, else its letter, asking for the icon the first time.</summary>
    public SourceItem Site(string address, string title, string host)
    {
        Want(host);
        return new SourceItem(address, title, host, _icons.TryGetValue(host, out ReadOnlyMemory<byte> pixels) ? pixels : ReadOnlyMemory<byte>.Empty);
    }

    /// <summary>Asks for a host's icon once; its answer is kept on the UI thread, and the rows are told.</summary>
    private void Want(string host)
    {
        if (host.Length == 0 || !_asked.Add(host))
        {
            return;
        }

        lock (_gate)
        {
            if (_asking >= MostAtOnce)
            {
                _waiting.Enqueue(host);
                return;
            }

            _asking++;
        }

        _ = AskAsync(host);
    }

    /// <summary>Asks for one icon, then for the next that waits, if any.</summary>
    private async Task AskAsync(string host)
    {
        ReadOnlyMemory<byte> pixels = ReadOnlyMemory<byte>.Empty;
        try
        {
            pixels = SourceItem.From(string.Empty, string.Empty, host, await _ask(host, CancellationToken.None).ConfigureAwait(false)).Pixels;
        }
        catch (Exception unanswered) when (unanswered is HostCallException or IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // No icon: the site keeps its letter.
        }

        string? next;
        lock (_gate)
        {
            if (!_waiting.TryDequeue(out next))
            {
                _asking--;
            }
        }

        if (next is not null)
        {
            _ = AskAsync(next);
        }

        if (!pixels.IsEmpty)
        {
            _ui.Post(() =>
            {
                _icons[host] = pixels;
                Changed?.Invoke(this, EventArgs.Empty);
            });
        }
    }
}
