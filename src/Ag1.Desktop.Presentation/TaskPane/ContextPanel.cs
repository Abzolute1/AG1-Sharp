using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// The Context section of the session panel (Session-v11; context pass 2B): one row with how full the window is, in a percent and a
/// small bar, that opens into the full breakdown of what the last request held: used of the window, a segmented bar, a line per kind
/// with its tokens and share, what is kept for the answer and what is free, what is stored outside the view and can all be read back,
/// and the working memory, whose choice opens from it with Auto's one-sentence reason. It reads <c>context.read</c> when the session
/// opens and follows <c>context.updated</c>; a session that has sent nothing yet says so. Every figure is the Host's.
/// </summary>
public sealed partial class ContextPanel : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;

    public ContextPanel(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = sessionId;
    }

    /// <summary>One line per kind in view, then what is kept for the answer and what is free.</summary>
    public ObservableCollection<ContextKind> Kinds { get; } = [];

    /// <summary>The working-memory choices, in the order the menu lists them.</summary>
    public IReadOnlyList<ContextModeChoice> Choices { get; } =
    [
        new("auto", "Auto", "Chosen for this model and this session, and adjusted as it goes."),
        new("lean", "Lean", "Keeps the least in view: fastest and cheapest; looks things up more often."),
        new("balanced", "Balanced", "A middle ground between speed and how much stays in view."),
        new("roomy", "Roomy", "Keeps the most in view: fewer lookups; slower and costlier requests."),
    ];

    /// <summary>Whether the Host has said anything of the session's context yet.</summary>
    [ObservableProperty]
    public partial bool IsKnown { get; private set; }

    /// <summary>Whether the session has sent a request; before that, the breakdown says so instead of figures.</summary>
    [ObservableProperty]
    public partial bool HasSent { get; private set; }

    /// <summary>How full the window is, for the row and the composer: <c>23%</c>; empty while unknown.</summary>
    [ObservableProperty]
    public partial string Percent { get; private set; } = string.Empty;

    /// <summary>How full the window is, from 0 to 1, for the small bar.</summary>
    [ObservableProperty]
    public partial double Fill { get; private set; }

    /// <summary>The breakdown's first line: <c>23% used</c>, or that nothing was sent yet.</summary>
    [ObservableProperty]
    public partial string UsedLine { get; private set; } = string.Empty;

    /// <summary>In view of the window, short: <c>46.1K / 200K</c>.</summary>
    [ObservableProperty]
    public partial string OfWindow { get; private set; } = string.Empty;

    /// <summary>Tokens stored outside the view that the model can read back, short: <c>380K</c>.</summary>
    [ObservableProperty]
    public partial string Stored { get; private set; } = string.Empty;

    /// <summary>What a screen reader says of the stored line.</summary>
    [ObservableProperty]
    public partial string StoredWords { get; private set; } = string.Empty;

    /// <summary>The working memory in a word: <c>Auto</c>, <c>Lean</c>, <c>Balanced</c>, <c>Roomy</c> or a fixed ceiling.</summary>
    [ObservableProperty]
    public partial string Mode { get; private set; } = "Auto";

    /// <summary>The Host's one plain sentence on why the working memory is what it is.</summary>
    [ObservableProperty]
    public partial string Reason { get; private set; } = string.Empty;

    /// <summary>The Host's sentence on the last rewrite of the view and why; empty when there was none.</summary>
    [ObservableProperty]
    public partial string LastRewrite { get; private set; } = string.Empty;

    /// <summary>What the panel says after a choice: that it applies at the next prompt, or why it was refused.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>The whole breakdown in one line, for a screen reader and the bar's tooltip.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = string.Empty;

    /// <summary>A token count, short: <c>950</c>, <c>46.1K</c>, <c>200K</c>, <c>1.2M</c>.</summary>
    public static string Tokens(long tokens) => tokens switch
    {
        < 1_000 => tokens.ToString(CultureInfo.CurrentCulture),
        < 1_000_000 => Trimmed(tokens / 1_000.0) + "K",
        _ => Trimmed(tokens / 1_000_000.0) + "M",
    };

    /// <summary>Reads what the session's last request held; a refusal leaves what is shown.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            ContextViewBody view = await _connection.CallAsync<ContextReadBody, ContextViewBody>(ContextMethods.Read, new ContextReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => Show(view));
        }
        catch (HostCallException)
        {
            // A Host before context pass 2B, or a session it cannot read: the section stays as it is.
        }
    }

    /// <summary>Chooses the session's working memory; it takes effect at its next prompt.</summary>
    public async Task ChooseAsync(ContextModeChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        try
        {
            ContextModeBody set = await _connection.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody(choice.Mode, SessionId: _sessionId), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                Mode = ModeWord(set.Mode, set.Ceiling);
                Note = "Applies from the next message.";
            });
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Note = "Not changed: " + refused.Message);
        }
    }

    /// <summary>One event of the subscription: the session's <c>context.updated</c> or <c>context.mode.changed</c>.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, ContextMethods.Updated, StringComparison.Ordinal) && IpcBody.Decode<ContextViewBody>(envelope.Body) is { } view && view.SessionId == _sessionId)
        {
            _ui.Post(() => Show(view));
        }
        else if (string.Equals(envelope.Method, ContextMethods.ModeChanged, StringComparison.Ordinal) && IpcBody.Decode<ContextModeBody>(envelope.Body) is { } mode && (mode.SessionId is null || mode.SessionId == _sessionId))
        {
            _ = LoadAsync(CancellationToken.None);
        }
    }

    /// <summary>Shows what the Host said of the session's context.</summary>
    public void Show(ContextViewBody view)
    {
        ArgumentNullException.ThrowIfNull(view);
        IsKnown = true;
        HasSent = view.Sent && view.Window > 0;
        Mode = ModeWord(view.Mode, string.Equals(view.Mode, "fixed", StringComparison.Ordinal) ? view.Ceiling : null);
        Reason = view.Reason;
        LastRewrite = view.LastRewrite ?? string.Empty;
        Kinds.Clear();
        if (!HasSent)
        {
            (Percent, Fill, UsedLine, OfWindow, Stored, StoredWords) = (string.Empty, 0, "Nothing sent yet", string.Empty, string.Empty, string.Empty);
            AccessibleName = "Context: nothing sent yet. Working memory " + Mode + ".";
            return;
        }

        double window = view.Window;
        Fill = Math.Clamp(view.InView / window, 0, 1);
        Percent = Whole(Fill) + "%";
        UsedLine = Percent + " used";
        OfWindow = Tokens(view.InView) + " / " + Tokens(view.Window);
        foreach ((string name, long tokens, string brush) in (ReadOnlySpan<(string, long, string)>)
        [
            ("Messages", view.Messages, ContextKind.Messages),
            ("Tool results", view.ToolResults, ContextKind.Results),
            ("Tools", view.Tools, ContextKind.Tools),
            ("System prompt", view.SystemPrompt, ContextKind.Rest),
            // The project's standing instructions and the file they come from (2026-12-10); shown only when the request had them.
            (view.InstructionsFile is { } file ? "Project instructions (" + file + ")" : "Project instructions", view.Instructions ?? 0, ContextKind.Rest),
            ("MCP tools", view.McpTools, ContextKind.Rest),
            ("Memory", view.Memory, ContextKind.Rest),
            ("Working state", view.WorkingState, ContextKind.Rest),
        ])
        {
            if (tokens > 0)
            {
                Kinds.Add(new ContextKind(name, tokens, tokens / window, brush));
            }
        }

        Kinds.Add(new ContextKind("Kept for the answer", view.Reserved, view.Reserved / window, ContextKind.Reserved));
        Kinds.Add(new ContextKind("Free space", view.Free, view.Free / window, ContextKind.Free));
        Stored = Tokens(view.Stored);
        StoredWords = string.Create(CultureInfo.CurrentCulture, $"{view.Stored:N0} tokens stored outside the view in {view.Retrievable} pieces; the model can read all of them back.");
        AccessibleName = string.Create(CultureInfo.CurrentCulture, $"Context {UsedLine}: {view.InView:N0} of {view.Window:N0} tokens in view; ") + string.Join(", ", Kinds.Select(static kind => kind.Name.ToLowerInvariant() + " " + kind.Tokens.ToString("N0", CultureInfo.CurrentCulture))) + ". Working memory " + Mode + ".";
    }

    private static string ModeWord(string mode, long? ceiling) => mode switch
    {
        "auto" or "model" => "Auto",
        "lean" => "Lean",
        "balanced" => "Balanced",
        "roomy" => "Roomy",
        "fixed" when ceiling is { } fixedAt => Tokens(fixedAt) + " fixed",
        _ => mode.Length > 0 ? char.ToUpperInvariant(mode[0]) + mode[1..] : "Auto",
    };

    private static string Whole(double share) => Math.Round(share * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture);

    private static string Trimmed(double value) => value >= 100 ? Math.Round(value).ToString("0", CultureInfo.CurrentCulture) : value.ToString("0.#", CultureInfo.CurrentCulture);
}
