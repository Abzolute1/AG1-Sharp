namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One session as the Host listed it: its id, its workspace, its state word (<c>active</c>, <c>suspended</c> or
/// <c>closed</c>), whether it is tainted, and its mode. Nothing here is the desktop's own (C3).
/// </summary>
/// <param name="SessionId">The session's id, as the Host formats it.</param>
/// <param name="WorkspaceId">Its workspace's id.</param>
/// <param name="State">The Host's state word.</param>
/// <param name="Tainted">Whether the Host marked the session tainted.</param>
/// <param name="Mode">The session's own mode, or null when it follows the policy's.</param>
/// <param name="Run">Its run state as the Host reads it (plan revision 73, C13): <c>idle</c>, <c>running</c>, <c>stalled</c> or <c>reviewRequired</c>.</param>
/// <param name="WorkspaceName">The workspace's directory name (C16); empty when the Host did not list it.</param>
/// <param name="Heading">The Host's title for it (C34): its goal's objective or its first prompt's first line; null before its first turn.</param>
/// <param name="LastActivityUtc">When its last event happened, as the Host listed it (C34); null when it did not say.</param>
/// <param name="WorkspacePath">The workspace's folder as the Host granted it; empty when the Host did not list it.</param>
/// <param name="Labels">The owner's labels and the session's live facts from <c>session.list</c> (2026-12-03); none from an older Host.</param>
public sealed record SessionItem(string SessionId, string WorkspaceId, string State, bool Tainted, string? Mode, string Run, string WorkspaceName = "", string? Heading = null, DateTimeOffset? LastActivityUtc = null, string WorkspacePath = "", SessionLabels? Labels = null)
{
    /// <summary>The labels, or none.</summary>
    public SessionLabels Facts => Labels ?? SessionLabels.None;

    /// <summary>Whether a turn the Host was sent for it has not ended, or it is running.</summary>
    public bool IsBusy => Facts.Busy || IsRunning;

    /// <summary>Whether a question of it waits for the owner's answer.</summary>
    public bool IsAsking => Facts.Asking || string.Equals(Run, "needsApproval", StringComparison.Ordinal);

    /// <summary>
    /// The session's name in the sidebar, the top bar and the palette (v11): the Host's title, or a placeholder until the Host
    /// has one, since a new session has none before its first message.
    /// </summary>
    public string Name => Heading is { Length: > 0 } heading ? heading : IsClosed ? "Untitled session" : "New session";

    /// <summary>Whether a turn of it runs now.</summary>
    public bool IsRunning => string.Equals(Run, "running", StringComparison.Ordinal);

    /// <summary>The session's id shortened for the list: its prefix and last 8 characters, the full id in its name.</summary>
    public string Title => SessionId.Length > 12 ? SessionId[..4] + "…" + SessionId[^8..] : SessionId;

    /// <summary>The name the views give the session: its workspace's, with the short id when the workspace is unknown.</summary>
    public string DisplayName => Heading is { Length: > 0 } heading ? heading : WorkspaceName.Length > 0 ? WorkspaceName : Title;

    /// <summary>Whether it is a chat with no folder, kept in the app's own folder: a file from anywhere on this PC can be attached to it.</summary>
    public bool IsChat => HostReads.IsChatFolder(WorkspacePath);

    /// <summary>Whether the session can take a prompt: a closed one cannot (C16).</summary>
    public bool IsClosed => string.Equals(State, "closed", StringComparison.Ordinal);

    /// <summary>
    /// Whether the background service paused it because it or the app closed while the session was open (the Host's <c>suspended</c>):
    /// opening it continues it (<c>session.resume</c>).
    /// </summary>
    public bool IsPaused => string.Equals(State, "suspended", StringComparison.Ordinal);

    /// <summary>
    /// Whether nothing has been said in it yet: no title of any kind (the Host titles a session by its first message or goal, or the
    /// owner's own), and nothing runs, waits or stalls.
    /// </summary>
    public bool IsBlank => Heading is not { Length: > 0 } && string.Equals(Run, "idle", StringComparison.Ordinal) && !Facts.Busy && !Facts.Asking;

    /// <summary>
    /// Whether the sidebar and the palette list it (the owner's of 2026-12-03): every session but a chat with no message yet. New
    /// session opens that chat again instead of making another, so empty chats never pile up as rows named "New session".
    /// </summary>
    public bool IsListed => !(IsChat && IsBlank);

    /// <summary>What a screen reader says of the session: its name, its state in words, and its id.</summary>
    public string AccessibleName => $"{Name}, {StateWords}, session {SessionId}";

    /// <summary>What the row shows beside the id: the run state while there is one, else the Host's state word.</summary>
    public string RunLabel => Run switch
    {
        "running" => "Running",
        "stalled" => "Stalled",
        "paused" => "Paused",
        "pausedAtLimit" => "Paused at its limit",
        "reviewRequired" => "Review required",
        "needsApproval" => "Needs approval",
        _ => State,
    };

    /// <summary>The second line of its row in the sidebar (C33, C34): its state in words, never in colour, and how long ago it was last active.</summary>
    public string StateLine => StateLineAt(TimeProvider.System.GetUtcNow());

    /// <summary>The second line of its row as it reads at <paramref name="now"/>.</summary>
    public string StateLineAt(DateTimeOffset now) => LastActivityUtc is { } last ? StateWords + " · " + Ago(now - last) : StateWords;

    /// <summary>How long ago, in words: <c>just now</c>, <c>4 min</c>, <c>2 h</c>, <c>yesterday</c> or <c>3 days</c>.</summary>
    public static string Ago(TimeSpan elapsed) => elapsed.TotalMinutes switch
    {
        < 1 => "just now",
        < 60 => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{(int)elapsed.TotalMinutes} min"),
        < 24 * 60 => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{(int)elapsed.TotalHours} h"),
        < 48 * 60 => "yesterday",
        _ => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{(int)elapsed.TotalDays} days"),
    };

    /// <summary>What a paused session says until opening it has continued it.</summary>
    public const string PausedWords = "Paused when the app closed";

    /// <summary>Its state in words, never in colour (C33).</summary>
    public string StateWords => Run switch
    {
        "running" => "Running",
        "stalled" => "Stalled",
        "paused" => "Goal paused",
        "pausedAtLimit" => "Goal paused at its limit",
        "reviewRequired" => "Waits for your review",
        "needsApproval" => "Needs your approval",
        _ => State switch
        {
            "closed" => "Closed",
            "suspended" => PausedWords,
            _ => "Idle",
        },
    };

    /// <summary>Whether it waits for the owner, so that its row reads a step brighter (C33).</summary>
    public bool NeedsOwner => Run is "reviewRequired" or "needsApproval";

    /// <summary>Its run state in lower-case words, for its name and the Advanced tab (C26).</summary>
    public string RunWords => Run switch
    {
        "reviewRequired" => "review required",
        "needsApproval" => "needs approval",
        "pausedAtLimit" => "paused at its limit",
        _ => Run,
    };
}
