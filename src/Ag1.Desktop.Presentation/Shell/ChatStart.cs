using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The start (the owner's of 2026-12-12, after the home of Claude's app): with a model a session could use and nothing open, one greeting
/// line by the part of the day and a box under it. Opening the app makes no session: the first send opens the chat as New session would
/// and sends the text as its first message, and the conversation takes over; a chat that cannot be opened leaves the text in the box and
/// says why, and a message the opened chat did not take is given back (<see cref="Returned"/>) for its composer, where the chat says why. The line is picked when the start is shown, never one of the last few shown, and stays while it is. On a data directory never greeted and with no session, the
/// three points of what AG1 does show under the box, once: the start's leaving, by a send or by anything else opened, marks it greeted.
/// </summary>
public sealed partial class ChatStart : ObservableObject
{
    private const string Refused = "The chat could not be started.";

    private readonly IChatOpening _opening;
    private readonly IUiDispatcher _ui;
    private readonly string? _greetingFile;
    private readonly TimeProvider _clock;
    private readonly IRandomSource _random;
    private readonly GreetingHistory _history;
    private bool _greeted;

    public ChatStart(IChatOpening opening, IUiDispatcher ui, string? greetingFile, TimeProvider? clock = null, IRandomSource? random = null, GreetingHistory? history = null)
    {
        _history = history ?? GreetingHistory.Load(null);
        _opening = opening;
        _ui = ui;
        _greetingFile = greetingFile;
        _clock = clock ?? TimeProvider.System;
        _random = random ?? new CryptoRandomSource();
    }

    /// <summary>The words of a send the opened chat did not take, with that chat's id: the window puts them back in its composer.</summary>
    public event EventHandler<ReturnedWordsEventArgs>? Returned;

    /// <summary>The three points of what AG1 does, shown under the box on the very first open.</summary>
    public static IReadOnlyList<string> Points { get; } =
    [
        "Plans first for larger tasks, and you approve the plan.",
        "Checks its own work before it calls a goal done.",
        "Records everything it does, so you can read it back.",
    ];

    /// <summary>Whether the start is on screen.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>The greeting line, picked when the start was shown.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = string.Empty;

    /// <summary>Whether the three points show under the box: the very first open only.</summary>
    [ObservableProperty]
    public partial bool ShowsPoints { get; private set; }

    /// <summary>What the owner has written in the box.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>Why the last send did not open a chat; null when nothing failed.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>Whether a send is opening its chat.</summary>
    [ObservableProperty]
    public partial bool IsSending { get; private set; }

    /// <summary>The name of the model a new chat starts with; empty when the Host names none.</summary>
    [ObservableProperty]
    public partial string Model { get; private set; } = string.Empty;

    /// <summary>The folder the chat opens in (a folder's "New session in this folder"); null for a chat with no folder.</summary>
    public string? WorkspaceId { get; private set; }

    /// <summary>Where the chat will work, said quietly under the box ("In notes"); null for a plain chat.</summary>
    [ObservableProperty]
    public partial string? Place { get; private set; }

    /// <summary>Shows a folder-picker result or its protected-folder explanation under the start composer.</summary>
    public void SetFolderNotice(string? notice) => Notice = string.IsNullOrWhiteSpace(notice) ? null : notice;

    /// <summary>
    /// Shows the start for a chat with <paramref name="model"/> in <paramref name="workspaceId"/>, whose folder is called
    /// <paramref name="folderName"/>; a start already shown keeps its line.
    /// </summary>
    public void Show(string? model, int sessions, string? workspaceId, string? folderName = null)
    {
        Model = model ?? string.Empty;
        WorkspaceId = workspaceId;
        Place = workspaceId is null ? null : "In " + (folderName ?? workspaceId);
        if (IsShown)
        {
            return;
        }

        Line = Greetings.Pick(_clock.GetLocalNow(), _random, _history.Recent);
        _history.Add(Line);
        _greeted = _greeted || _greetingFile is null || Greeting.Greeted(_greetingFile, sessions);
        ShowsPoints = !_greeted;
        Notice = null;
        IsShown = true;
    }

    /// <summary>Takes the start away: once it has shown the points, the data directory is greeted.</summary>
    public void Hide()
    {
        if (!IsShown)
        {
            return;
        }

        IsShown = false;
        if (ShowsPoints)
        {
            ShowsPoints = false;
            _greeted = true;
            Greeting.Mark(_greetingFile!);
        }
    }

    /// <summary>Opens the chat and sends what the box holds as its first message; a chat that cannot be opened keeps the text and says why.</summary>
    public async Task SendAsync(CancellationToken cancellationToken)
    {
        string draft = Text;
        string text = draft.Trim();
        if (text.Length == 0 || IsSending)
        {
            return;
        }

        IsSending = true;
        Notice = null;
        (string? id, string? notice) opened;
        try
        {
            opened = await _opening.OpenAsync(WorkspaceId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            opened = (null, Refused);
        }

        if (opened.id is not { } session)
        {
            _ui.Post(() =>
            {
                IsSending = false;
                Notice = opened.notice ?? Refused;
            });
            return;
        }

        _ui.Post(() =>
        {
            IsSending = false;
            if (string.Equals(Text, draft, StringComparison.Ordinal))
            {
                Text = string.Empty;
            }

            Hide();
        });
        bool taken;
        try
        {
            taken = await _opening.SendAsync(session, text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            taken = false;
        }

        if (!taken)
        {
            _ui.Post(() => Returned?.Invoke(this, new ReturnedWordsEventArgs(session, text)));
        }
    }
}
