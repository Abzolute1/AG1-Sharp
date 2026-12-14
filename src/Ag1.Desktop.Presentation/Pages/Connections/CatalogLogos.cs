using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The logos of the MCP directory's rows and of the servers added from it (D-P8-56): each asked of the Host (<c>mcp.catalog.icon</c>) once,
/// the first time a row shows it, at most <see cref="MostAtOnce"/> at a time, and kept while the window is open; asked again for the
/// other colour scheme when the window's changes. Kept and told on the UI thread, so that a row swaps its initials for the logo when it
/// arrives. A logo is pixels the Host decoded; anything else the Host sends is no logo. Nothing here decodes an image.
/// </summary>
public sealed class CatalogLogos
{
    /// <summary>The most logos asked for at once.</summary>
    public const int MostAtOnce = 4;

    private readonly Func<string, string, CancellationToken, Task<McpCatalogIconResultBody>> _ask;
    private readonly IUiDispatcher _ui;
    private readonly Lock _gate = new();
    private readonly Queue<(string Id, string Theme)> _waiting = new();
    private readonly Dictionary<string, CatalogLogo> _logos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private int _asking;
    private string _theme = McpCatalogThemes.Dark;

    /// <summary>Logos asked with <paramref name="ask"/> (an entry's id and the colour scheme), kept on <paramref name="ui"/>.</summary>
    public CatalogLogos(Func<string, string, CancellationToken, Task<McpCatalogIconResultBody>> ask, IUiDispatcher ui)
    {
        _ask = ask;
        _ui = ui;
    }

    /// <summary>Raised on the UI thread when a logo arrived; rows ask <see cref="Of"/> again.</summary>
    public event EventHandler? Arrived;

    /// <summary>The logo of entry <paramref name="id"/> when it has arrived; null until then, or when it has none.</summary>
    public CatalogLogo? Of(string? id) => id is not null && _logos.TryGetValue(id, out CatalogLogo? logo) ? logo : null;

    /// <summary>
    /// Asks for entry <paramref name="id"/>'s logo for a window of <paramref name="theme"/> (one of <see cref="McpCatalogThemes"/>), once;
    /// on the UI thread. A change of scheme lets every logo go and asks again as rows show them.
    /// </summary>
    public void Want(string? id, string theme)
    {
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        if (!string.Equals(theme, _theme, StringComparison.Ordinal))
        {
            _theme = theme;
            _logos.Clear();
            _asked.Clear();
        }

        if (!_asked.Add(id))
        {
            return;
        }

        lock (_gate)
        {
            if (_asking >= MostAtOnce)
            {
                _waiting.Enqueue((id, theme));
                return;
            }

            _asking++;
        }

        _ = AskAsync(id, theme);
    }

    /// <summary>A logo as the Host sent it: <paramref name="size"/> square of premultiplied BGRA in base64; null for anything else.</summary>
    public static CatalogLogo? From(string? icon, int size)
    {
        if (icon is null || size is < 1 or > 256)
        {
            return null;
        }

        byte[] pixels;
        try
        {
            pixels = Convert.FromBase64String(icon);
        }
        catch (FormatException)
        {
            return null;
        }

        return pixels.Length == size * size * 4 ? new CatalogLogo(pixels, size) : null;
    }

    /// <summary>Asks for one logo, then for the next that waits, if any.</summary>
    private async Task AskAsync(string id, string theme)
    {
        CatalogLogo? logo = null;
        try
        {
            McpCatalogIconResultBody answer = await _ask(id, theme, CancellationToken.None).ConfigureAwait(false);
            logo = From(answer.Icon, answer.Size);
        }
        catch (Exception unanswered) when (unanswered is HostCallException or IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // No logo: the row keeps its initials.
        }

        (string Id, string Theme) next;
        bool more;
        lock (_gate)
        {
            more = _waiting.TryDequeue(out next);
            if (!more)
            {
                _asking--;
            }
        }

        if (more)
        {
            _ = AskAsync(next.Id, next.Theme);
        }

        if (logo is not null)
        {
            _ui.Post(() =>
            {
                if (string.Equals(theme, _theme, StringComparison.Ordinal))
                {
                    _logos[id] = logo;
                    Arrived?.Invoke(this, EventArgs.Empty);
                }
            });
        }
    }
}
