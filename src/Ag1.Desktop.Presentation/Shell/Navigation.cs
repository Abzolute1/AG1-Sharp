using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// Where the window is, and where it was (v11, the top bar's back and forward; D19): a place is a page of the main region
/// (<c>settings</c>, <c>workspaces</c>, <c>models</c>, <c>secrets</c>, <c>record</c>, or empty for the sessions) with the session
/// selected there. Showing another page or choosing another session leaves a place behind; back returns to it, forward undoes
/// a back. A session the Host no longer lists is skipped over. Nothing here reaches the Host.
/// </summary>
public sealed partial class Navigation : ObservableObject
{
    /// <summary>How many places back are kept.</summary>
    public const int Depth = 50;

    private readonly ShellViewModel _shell;
    private readonly List<Place> _back = [];
    private readonly List<Place> _forward = [];
    private string? _sessionId;
    private bool _moving;

    public Navigation(ShellViewModel shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        _sessionId = shell.SelectedSession?.SessionId;
        shell.PropertyChanged += OnShellChanged;
    }

    /// <summary>The page shown in the main region; empty for the sessions.</summary>
    [ObservableProperty]
    public partial string Page { get; private set; } = string.Empty;

    /// <summary>Whether a page, not the sessions, fills the main region.</summary>
    public bool ShowingPage => Page.Length > 0;

    /// <summary>Whether there is a place to go back to.</summary>
    public bool CanGoBack => _back.Count > 0;

    /// <summary>Whether a back can be undone.</summary>
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Shows <paramref name="page"/>, leaving the place before it behind; nothing when it is already shown.</summary>
    public void Show(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.Equals(Page, page, StringComparison.Ordinal))
        {
            return;
        }

        Leave();
        Page = page;
    }

    /// <summary>Opens <paramref name="session"/> in the sessions' view: one place left behind, whatever page was shown.</summary>
    public void Open(SessionItem session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Page.Length == 0 && string.Equals(session.SessionId, _sessionId, StringComparison.Ordinal))
        {
            _shell.SelectedSession = session;
            return;
        }

        if (_sessionId is not null || Page.Length > 0)
        {
            Leave();
        }

        _moving = true;
        try
        {
            _shell.SelectedSession = session;
            Page = string.Empty;
        }
        finally
        {
            _moving = false;
        }
    }

    /// <summary>Returns to the place before this one.</summary>
    public void Back() => Move(_back, _forward);

    /// <summary>Undoes the last back.</summary>
    public void Forward() => Move(_forward, _back);

    partial void OnPageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowingPage));
    }

    private Place Here => new(Page, _sessionId);

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!string.Equals(args.PropertyName, nameof(ShellViewModel.SelectedSession), StringComparison.Ordinal))
        {
            return;
        }

        string? chosen = _shell.SelectedSession?.SessionId;
        if (string.Equals(chosen, _sessionId, StringComparison.Ordinal))
        {
            // The Host's refresh put the same session back.
            return;
        }

        if (!_moving && !_shell.IsReplacing && _sessionId is not null)
        {
            Leave();
        }

        _sessionId = chosen;
    }

    /// <summary>A new place is reached: the one left goes on the back list, and forward is forgotten.</summary>
    private void Leave()
    {
        if (_back.Count == 0 || _back[^1] != Here)
        {
            _back.Add(Here);
        }

        if (_back.Count > Depth)
        {
            _back.RemoveAt(0);
        }

        _forward.Clear();
        Changed();
    }

    private void Move(List<Place> from, List<Place> to)
    {
        while (from.Count > 0)
        {
            Place place = from[^1];
            from.RemoveAt(from.Count - 1);
            SessionItem? session = place.SessionId is { } id ? _shell.Sessions.FirstOrDefault(item => string.Equals(item.SessionId, id, StringComparison.Ordinal)) : null;
            if (place.SessionId is not null && session is null)
            {
                // The Host no longer lists it.
                continue;
            }

            to.Add(Here);
            _moving = true;
            try
            {
                if (session is not null)
                {
                    _shell.SelectedSession = session;
                }

                Page = place.Page;
            }
            finally
            {
                _moving = false;
            }

            break;
        }

        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    /// <summary>A page and the session selected there.</summary>
    private sealed record Place(string Page, string? SessionId);
}
