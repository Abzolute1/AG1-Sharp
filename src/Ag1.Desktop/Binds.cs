using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>
/// The functions the main window's bindings call (contract 3): each turns values the view models hold into what a view
/// shows, and decides nothing. Moved out of the window's code so that each stays within the source scan's bound (C26).
/// </summary>
internal static class Binds
{
    internal static Visibility Showing(ConnectionState state, string which, bool settings) =>
        !settings && string.Equals(state.ToString(), which, StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility ShowingProblem(ConnectionState state, bool settings) =>
        !settings && state is ConnectionState.Failed or ConnectionState.Disconnected ? Visibility.Visible : Visibility.Collapsed;

    internal static string ProblemHeading(ConnectionState state) =>
        state == ConnectionState.Disconnected ? "The connection to the background service ended" : "The background service refused the connection";

    internal static Visibility ShowingNoSelection(ConnectionState state, SessionItem? selected, bool settings) =>
        !settings && state == ConnectionState.Connected && selected is null ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility ShowingSession(ConnectionState state, SessionItem? selected, bool settings) =>
        !settings && state == ConnectionState.Connected && selected is not null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The filled part of a request's bar (C24).</summary>
    internal static GridLength Filled(double fill) => new(Math.Max(fill, 0.0001), GridUnitType.Star);

    /// <summary>The empty part of a request's bar (C24).</summary>
    internal static GridLength Left(double fill) => new(Math.Max(1 - fill, 0.0001), GridUnitType.Star);

    /// <summary>A todo item's mark (C23): an empty box, a half box, a ticked box or a cross.</summary>
    internal static string TodoGlyph(string status) => status switch
    {
        "inProgress" => "",
        "done" => "",
        "cancelled" => "",
        _ => "",
    };

    /// <summary>A settled item reads muted; one still to do in the foreground colour (C23).</summary>
    internal static Microsoft.UI.Xaml.Media.Brush SettledBrush(bool settled) => Brush(settled ? "Ag1MutedForegroundBrush" : "Ag1ForegroundBrush");

    internal static bool CanCompose(SessionItem? selected) => selected is { IsClosed: false };

    /// <summary>Whether the Host is connected, so that a new session can be started.</summary>
    internal static bool IsConnected(ConnectionState state) => state == ConnectionState.Connected;

    /// <summary>The composer's placeholder (D5): short, in the person's words; how to send is the send button's tooltip.</summary>
    internal static string ComposerHint(SessionItem? selected, int turns, bool running, bool offered = false) => selected switch
    {
        { IsClosed: true } => "This session is closed.",
        _ when running => "Send an update, or Ctrl+Enter to queue",

        // A decision card shows its buttons above (2026-12-10): they are shortcuts, and a reply of the owner's own answers it as well.
        _ when offered => "Or write your own reply",
        _ when turns == 0 => "Ask for a change…",
        _ => "Reply…",
    };

    /// <summary>During a turn, show Send when there is text to offer.</summary>
    internal static Visibility SendShown(bool running, string text) => !running || !string.IsNullOrWhiteSpace(text) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The automation id of a session's rename field.</summary>
    internal static string RenameId(string sessionId) => "sidebar.rename." + sessionId;

    /// <summary>What Enter does with plain text while the model is working.</summary>
    internal static string SendTip(bool running) => running ? "Send after this step (Enter). Files, plans and goals wait for a new turn." : "Send (Enter)";

    /// <summary>Queue is the explicit alternative to steering a running turn.</summary>
    internal static Visibility QueueShown(bool running, string text) => running && !string.IsNullOrWhiteSpace(text) ? Visibility.Visible : Visibility.Collapsed;

    internal static string GoalName(string? objective, string? state) => $"Goal, {state}. {objective}. Show details and actions";

    internal static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A shared brush by its key.</summary>
    private static Microsoft.UI.Xaml.Media.Brush Brush(string key) => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];

    internal static Visibility Hidden(bool hidden) => hidden ? Visibility.Collapsed : Visibility.Visible;

    internal static bool Not(bool value) => !value;

    /// <summary>An attached file's tooltip, its path; none for a long paste, whose own row says "Read it" (row D-P8-120).</summary>
    internal static string? AttachedTip(string path, bool pasted) => pasted ? null : path;

    /// <summary>The empty conversation's line shows while the transcript has no block (v11 stage A's first state).</summary>
    internal static Visibility EmptyConversation(int blocks, bool read) => blocks == 0 && read ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility HasWords(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;


    internal static Visibility EmptyListVisibility(ConnectionState state, int count) =>
        state == ConnectionState.Connected && count == 0 ? Visibility.Visible : Visibility.Collapsed;

    internal static string NoSelectionHeading(int count) => count == 0 ? "No sessions yet" : "Choose a session";

    internal static string NoSelectionText(int count) => count == 0
        ? "Start one with New session, or from the command line with ag1s run. A chat appears in the list once you send its first message."
        : "Pick one in the list, or start a new one.";

    internal static string HeaderTitle(SessionItem? selected, string page) => page switch
    {
        _ when Ag1.Desktop.Presentation.Pages.SettingsSection.Of(page) is not null => "Settings",
        "record" => (selected?.DisplayName ?? "Session") + " · record",
        _ => selected?.DisplayName ?? "AG1 Sharp",
    };

    /// <summary>The glyph of a session's run state in the session panel (C32); the state is always said in words beside it.</summary>
    internal static string StateGlyph(string kind) => ((char)(kind switch
    {
        "running" => 0xE768,
        "attention" => 0xE7BA,
        "stalled" => 0xE769,
        "closed" => 0xE711,
        _ => 0xE823,
    })).ToString();

    /// <summary>The session title's name for a screen reader: what it says, and that it opens a menu (C33).</summary>
    internal static string TitleMenuName(SessionItem? selected, string page) => HeaderTitle(selected, page) + (selected is null || page.Length > 0 ? string.Empty : ": the session's menu");

    /// <summary>A row's state line: the text's own colour when it waits for the owner, else muted (C33).</summary>
    internal static Microsoft.UI.Xaml.Media.Brush StateLineBrush(bool strong) =>
        (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[strong ? "Ag1ForegroundBrush" : "Ag1MutedForegroundBrush"];

    /// <summary>The session's access and whether its input is trusted, on one line of the panel (C33).</summary>
    internal static string AccessLine(string mode, string trust) => mode.Length == 0 ? trust : mode + " · " + trust;

    /// <summary>A worker's or a task's glyph, neutral in every state (C34): a ring while it runs, a check once done.</summary>
    internal static string WorkGlyph(string state) => ((char)(state switch
    {
        "running" => 0xE916,
        "done" or "exited" => 0xE73E,
        "suspended" => 0xE769,
        _ => 0xE711,
    })).ToString();

    /// <summary>A todo item's text: its own colour while it is still to do, muted once done or cancelled (C33).</summary>
    internal static Microsoft.UI.Xaml.Media.Brush TodoBrush(string status) => StateLineBrush(status is not ("done" or "cancelled"));

    /// <summary>A done item is struck through (C33).</summary>
    internal static Windows.UI.Text.TextDecorations TodoDecorations(string status) =>
        string.Equals(status, "done", StringComparison.Ordinal) ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None;

    /// <summary>Lines added, for example <c>+14</c>; empty when unknown (C33).</summary>
    internal static string Added(int? added) => added is { } count ? "+" + count.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Lines removed, for example <c>−5</c> with a minus sign; empty when unknown (C33).</summary>
    internal static string Removed(int? removed) => removed is { } count ? ((char)0x2212).ToString() + count.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>How full the context is, under the input (C33); empty when none was compiled yet.</summary>
    internal static string ContextLabel(string percent) => percent;

    /// <summary>The automation id of a row's options button (C33).</summary>
    internal static string OptionsId(string sessionId) => "sidebar.options." + sessionId;

    /// <summary>The name of a row's options button (C33).</summary>
    internal static string OptionsName(string name) => "Options for " + name;

    /// <summary>Whether <paramref name="page"/> is the one shown (C30).</summary>
    internal static Visibility PageVisibility(string shown, string page) => string.Equals(shown, page, StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    internal static string SelectedId(SessionItem? selected) => selected?.SessionId ?? string.Empty;

    internal static string SelectedWorkspace(SessionItem? selected) => selected?.WorkspaceId ?? string.Empty;

    /// <summary>The selected session's state in the top bar (D5): its state in words and how long ago it was active, never the Host's word.</summary>
    internal static string SelectedState(SessionItem? selected, bool rendering) => rendering ? "Working" : selected?.StateLine ?? string.Empty;

    /// <summary>The selected session's state for the state's tooltip, in the same plain words with when it was last active; null without a session.</summary>
    internal static string? SelectedStateDetail(SessionItem? selected, bool rendering) => rendering ? "Waiting for the image model" : selected is null
        ? null
        : selected.LastActivityUtc is { } last ? selected.StateWords + ", last active " + last.ToLocalTime().ToString("f", System.Globalization.CultureInfo.CurrentCulture) : selected.StateWords;

    /// <summary>The workspace before the title in the top bar's crumb; empty on a page or when it would repeat the title.</summary>
    internal static string Crumb(SessionItem? selected, string page) =>
        page.Length == 0 && selected is { WorkspaceName.Length: > 0 } session && !string.Equals(session.WorkspaceName, session.DisplayName, StringComparison.Ordinal)
            ? session.WorkspaceName
            : string.Empty;

    /// <summary>Whether the crumb shows a workspace.</summary>
    internal static Visibility CrumbVisibility(SessionItem? selected, string page) => HasWords(Crumb(selected, page));

    /// <summary>An uppercase label (v11's 11 px labels); the label's automation name keeps the text's own case.</summary>
    internal static string Label(string text) => (text ?? string.Empty).ToUpper(System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>A sidebar row's tesseract spinner, shown while its session runs.</summary>
    internal static Visibility RunningVisibility(string run) => Shown(string.Equals(run, "running", StringComparison.Ordinal));

    /// <summary>A sidebar row's title reads Geist Medium while its session runs or waits for the owner, regular otherwise.</summary>
    internal static Style RowTitleStyle(string run, bool waiting) =>
        (Style)Application.Current.Resources[waiting || string.Equals(run, "running", StringComparison.Ordinal) ? "Ag1TextUiMedium" : "Ag1TextUi"];

    /// <summary>A sidebar row's title colour: the foreground while it runs or waits, a step softer at rest, muted once closed.</summary>
    internal static Microsoft.UI.Xaml.Media.Brush RowTitleBrush(string run, bool waiting, bool closed) =>
        Brush(closed ? "Ag1MutedForegroundBrush" : waiting || string.Equals(run, "running", StringComparison.Ordinal) ? "Ag1ForegroundBrush" : "Ag1SoftForegroundBrush");

    /// <summary>What a row that waits for the owner says at its end: Approval or Review.</summary>
    internal static string WaitingWord(string run) => string.Equals(run, "reviewRequired", StringComparison.Ordinal) ? "Review" : "Approval";

    /// <summary>A row's age at its end: <c>now</c>, <c>4m</c>, <c>2h</c>, a weekday within the week, else the date; <c>Closed</c> once closed.</summary>
    internal static string RowAge(string state, DateTimeOffset? lastActivity)
    {
        if (string.Equals(state, "closed", StringComparison.Ordinal))
        {
            return "Closed";
        }

        if (lastActivity is not { } last)
        {
            return string.Empty;
        }

        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        TimeSpan ago = now - last;
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        return ago.TotalMinutes switch
        {
            < 1 => "now",
            < 60 => ((int)ago.TotalMinutes).ToString(culture) + "m",
            < 24 * 60 => ((int)ago.TotalHours).ToString(culture) + "h",
            < 7 * 24 * 60 => last.ToLocalTime().ToString("ddd", culture),
            _ => last.ToLocalTime().ToString("d MMM", culture),
        };
    }

    /// <summary>The session's facts for the Advanced tab (C26), as the Host listed them.</summary>
    internal static string SessionFacts(SessionItem? selected) => selected is null
        ? "No session is chosen."
        : string.Join('\n', "Id: " + selected.SessionId, "Workspace: " + selected.WorkspaceId, "State: " + selected.StateWords, "Mode: " + (selected.Mode ?? "follows the policy"), "Content from outside its folder: " + (selected.Tainted ? "yes" : "no"));

    /// <summary>The Host's facts for the Advanced tab (C26), as <c>host.status</c> answered when the window connected.</summary>
    internal static string HostFacts(HostStatusBody? status) => status is null
        ? "Not connected."
        : string.Join('\n', "Build: " + status.BuildId, "Process: " + status.Pid.ToString(System.Globalization.CultureInfo.CurrentCulture), "This connection's role: " + status.Role, "Epoch: " + status.Epoch.ToString(System.Globalization.CultureInfo.CurrentCulture), "Journal head: " + status.Head.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), "Offline: " + (status.Offline ? "yes" : "no"), status.RoleReason is { } reason ? "Not an owner, because " + reason : "Owner-only actions: " + (string.Equals(status.Role, IpcProtocol.OwnerRole, StringComparison.Ordinal) ? "available" : "not asked for"));

    /// <summary>The colour of a change's kind (C26): the destructive colour for one whose state is not known.</summary>
    internal static Microsoft.UI.Xaml.Media.Brush ChangeBrush(bool uncertain) => Brush(uncertain ? "Ag1DestructiveBrush" : "Ag1MutedForegroundBrush");

    /// <summary>The Host's state at the sidebar's foot, in a few plain words (D5).</summary>
    internal static string HostStatusText(ConnectionState state, HostStatusBody? status) => state switch
    {
        ConnectionState.Connected when status is not null => "Connected",
        ConnectionState.Connecting => "Connecting",
        ConnectionState.HostNotRunning => "Background service not running",
        ConnectionState.Disconnected => "Disconnected",
        _ => "Not connected",
    };

    /// <summary>The same for a screen reader, with what the Host answered: its build, whether it is offline, and this window's role.</summary>
    internal static string HostStatusName(ConnectionState state, HostStatusBody? status) => state == ConnectionState.Connected && status is not null
        ? "Connected: " + status.BuildId + (status.Offline ? ", offline" : string.Empty) + ", " + status.Role
        : HostStatusText(state, status);

    /// <summary>The Host's state's tooltip, in words; null when there is nothing more to say.</summary>
    internal static string? HostStatusDetail(ConnectionState state, HostStatusBody? status) => state == ConnectionState.Connected && status is not null
        ? "Build " + status.BuildId + (status.Offline ? ", offline" : string.Empty) + ". This window " + (string.Equals(status.Role, IpcProtocol.OwnerRole, StringComparison.Ordinal) ? "can approve actions." : "shows what the background service reports and cannot approve.")
        : null;
}
