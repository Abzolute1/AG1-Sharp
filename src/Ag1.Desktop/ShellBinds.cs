using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// The functions the shell's own bindings call (v11, stage C): the sidebar's rows, the reconnecting line, the journal's banner and
/// the top bar's title. Each turns what the view models hold into what a view shows, and decides nothing.
/// </summary>
internal static class ShellBinds
{
    /// <summary>A brush of the theme by its key.</summary>
    internal static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>The sidebar's quiet line about Windows' room for sandboxes; empty while there is room.</summary>
    internal static string SandboxLine(HostStatusBody? status) => SandboxNotice.Of(status)?.Line ?? string.Empty;

    /// <summary>The background service's own words about it, for the tooltip and a screen reader.</summary>
    internal static string SandboxDetail(HostStatusBody? status) => SandboxNotice.Of(status)?.Detail ?? string.Empty;

    /// <summary>Its ink: the muted grey, or the reading colour when Windows has no room left.</summary>
    internal static Brush SandboxInk(HostStatusBody? status) => Brush(SandboxNotice.Of(status) is { IsProblem: true } ? "Ag1ForegroundBrush" : "Ag1SubtleForegroundBrush");

    /// <summary>Whether the line shows at all.</summary>
    internal static Visibility SandboxShown(HostStatusBody? status) => SandboxNotice.Of(status) is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The small outline mark, only when Windows has no room left.</summary>
    internal static Visibility SandboxMark(HostStatusBody? status) => SandboxNotice.Of(status) is { IsProblem: true } ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A row's title: the foreground while it runs or waits, a step softer at rest, muted once closed.</summary>
    internal static Brush RowTitleBrush(bool prominent, bool closed) => Brush(closed ? "Ag1MutedForegroundBrush" : prominent ? "Ag1ForegroundBrush" : "Ag1SoftForegroundBrush");

    /// <summary>A row's title reads Geist Medium while it runs or waits for the owner.</summary>
    internal static Style RowTitleStyle(bool prominent) => (Style)Application.Current.Resources[prominent ? "Ag1TextUiMedium" : "Ag1TextUi"];

    /// <summary>A row's end: the foreground when it says what waits, the subtle colour for an age.</summary>
    internal static Brush TrailingBrush(bool strong) => Brush(strong ? "Ag1ForegroundBrush" : "Ag1SubtleForegroundBrush");

    /// <summary>Whether the row's glyph is <paramref name="which"/>.</summary>
    internal static Visibility GlyphIs(string glyph, string which) => Binds.Shown(string.Equals(glyph, which, StringComparison.Ordinal));

    /// <summary>The sessions read a step quieter while the shell connects again (audit D16).</summary>
    internal static double ListOpacity(ConnectionState state) => state == ConnectionState.Reconnecting ? 0.55 : 1.0;

    /// <summary>Whether the shell connects again, so that the sidebar says so.</summary>
    internal static Visibility Reconnecting(ConnectionState state) => Binds.Shown(state == ConnectionState.Reconnecting);

    /// <summary>The reconnecting line's words: it connects again, and, after a few attempts, that the Host may not be running.</summary>
    internal static string ReconnectingText(int failures) => failures >= ReconnectPolicy.OfferStartAfter
        ? "The background service is not answering. Still trying…"
        : "Reconnecting…";

    /// <summary>Whether "Start the Host" is offered: after a few failed attempts.</summary>
    internal static Visibility OfferStart(ConnectionState state, int failures) => Binds.Shown(state == ConnectionState.Reconnecting && failures >= ReconnectPolicy.OfferStartAfter);

    /// <summary>The session view is shown while connected, and kept while the shell connects again (audit D16).</summary>
    internal static Visibility ShowingSession(ConnectionState state, SessionItem? selected, bool page) =>
        Binds.Shown(!page && state is ConnectionState.Connected or ConnectionState.Reconnecting && selected is not null);

    /// <summary>The offer to open the mockup board (plan revision 177): shown over a session whose <c>mockups</c> folder holds any.</summary>
    internal static Visibility ShowingMockups(ConnectionState state, SessionItem? selected, bool page, int mockups) =>
        Binds.Shown(!page && state == ConnectionState.Connected && selected is not null && mockups > 0);

    /// <summary>The offer's tooltip: what it opens, and how many.</summary>
    internal static string MockupsTip(int mockups) =>
        mockups == 1 ? "Open the board of mockups/ (1 mockup)" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Open the board of mockups/ ({mockups} mockups)");

    /// <summary>The way back to a closed preview (row D-P8-117): shown over a session that has a page the pane showed.</summary>
    internal static Visibility ShowingPreview(ConnectionState state, SessionItem? selected, bool page, bool hasPreview) =>
        Binds.Shown(!page && state is ConnectionState.Connected or ConnectionState.Reconnecting && selected is not null && hasPreview);

    /// <summary>What "Preview" does now, with its key.</summary>
    internal static string PreviewTip(bool shown) => Tip(PreviewName(shown), Shortcuts.Preview);

    /// <summary>What "Preview" does now, for a screen reader.</summary>
    internal static string PreviewName(bool shown) => shown ? "Hide the preview" : "Show the preview";

    /// <summary>The "choose a session" state is shown while connected, and kept while the shell connects again.</summary>
    internal static Visibility ShowingNoSelection(ConnectionState state, SessionItem? selected, bool page) =>
        Binds.Shown(!page && state is ConnectionState.Connected or ConnectionState.Reconnecting && selected is null);

    internal static Visibility ServiceReady(ConnectionState state) => Binds.Shown(state is ConnectionState.Connected);

    internal static Visibility ServiceUnavailable(ConnectionState state) => Binds.Shown(state is not ConnectionState.Connected);

    internal static string HostTip(ConnectionState state, HostStatusBody? status) =>
        "Background service · " + HostStatusText(state, status);

    /// <summary>The Host's state at the sidebar's foot, in a few plain words (D5).</summary>
    internal static string HostStatusText(ConnectionState state, HostStatusBody? status) => state == ConnectionState.Reconnecting
        ? "Reconnecting"
        : Binds.HostStatusText(state, status);

    /// <summary>The same for a screen reader.</summary>
    internal static string HostStatusName(ConnectionState state, HostStatusBody? status) => state == ConnectionState.Reconnecting
        ? "Reconnecting to the background service; the sessions shown are as it last listed them"
        : Binds.HostStatusName(state, status);

    /// <summary>The top bar's title (D19): a page's name, else the session's, with a placeholder until the Host names it.</summary>
    internal static string HeaderTitle(SessionItem? selected, string page) => page.Length > 0 || selected is null
        ? Binds.HeaderTitle(selected, page)
        : selected.Name;

    /// <summary>The title's name for a screen reader: what it says, and that it opens the session's menu.</summary>
    internal static string TitleMenuName(SessionItem? selected, string page) =>
        HeaderTitle(selected, page) + (selected is null || page.Length > 0 ? string.Empty : ": the session's menu");

    /// <summary>The banner is shown while the Host cannot save.</summary>
    internal static Visibility BannerVisibility(JournalBanner? banner) => Binds.Shown(banner is not null);

    /// <summary>The banner's line.</summary>
    internal static string BannerText(JournalBanner? banner) => banner?.Headline ?? string.Empty;

    /// <summary>The banner's name for a screen reader.</summary>
    internal static string BannerName(JournalBanner? banner) => banner?.AccessibleName ?? string.Empty;

    /// <summary>The Host's words in full, for the banner's tooltip.</summary>
    internal static string? BannerDetail(JournalBanner? banner) => banner is { Detail.Length: > 0 } shown ? shown.Detail : null;

    /// <summary>Whether the banner offers "How to repair".</summary>
    internal static Visibility RepairVisibility(JournalBanner? banner) => Binds.Shown(banner is { HasRepair: true });

    /// <summary>What is wrong, in the Host's words, above the repair.</summary>
    internal static string RepairReason(JournalBanner? banner) => banner?.Reason ?? string.Empty;

    /// <summary>The step before the command.</summary>
    internal static string RepairBefore(JournalBanner? banner) => banner?.Before ?? string.Empty;

    /// <summary>The Host's words after the command.</summary>
    internal static string RepairAfter(JournalBanner? banner) => banner?.After ?? string.Empty;

    /// <summary>The repair command the Host named.</summary>
    internal static string RepairCommand(JournalBanner? banner) => banner?.Command ?? string.Empty;

    /// <summary>The context's figure under the composer: <c>23%</c>; empty when none was compiled.</summary>
    internal static string ContextTip(string percent, string words) => percent.Length == 0 ? words : "Context " + percent + ": " + words;

    /// <summary>A shortcut's keys for a tooltip: <c>New session (Ctrl+N)</c>.</summary>
    internal static string Tip(string words, string shortcut) => words + " (" + Shortcuts.Of(shortcut).Gesture + ")";

    /// <summary>A shortcut's row in Settings for a screen reader: what it does, then its keys in words.</summary>
    internal static string ShortcutName(string description, string spoken) => description + ": " + spoken;

    /// <summary>A shortcut's keys as the sidebar's rows show them: <c>Ctrl K</c>.</summary>
    internal static string Keys(string shortcut) => Shortcuts.Of(shortcut).Keys;
}
