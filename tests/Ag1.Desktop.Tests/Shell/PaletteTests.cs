using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The command palette (v11, stage C): its matching ranks what a person means first, its keyboard moves the selection and wraps,
/// and its results change only with the query, never under the pointer. The sessions and commands are test data.
/// </summary>
public sealed class PaletteTests
{
    private static readonly PaletteEntry[] Commands =
    [
        new("new-session", "New session", string.Empty, "Ctrl N", "start create"),
        new("sidebar", "Show or hide the sidebar", string.Empty, "Ctrl B", "toggle"),
        new("panel", "Show or hide the session panel", string.Empty, "Ctrl J", "toggle details"),
        new("settings", "Settings", string.Empty, "Ctrl ,", "preferences"),
        new("theme.Light", "Theme: Light", string.Empty, string.Empty, "theme appearance"),
        new("models", "Models", string.Empty, string.Empty, "provider profile"),
    ];

    [Fact]
    public void A_query_matches_its_letters_in_order_and_ranks_word_starts_runs_and_prefixes_first()
    {
        Assert.Equal(0, FuzzyMatch.Score(string.Empty, "anything"));
        Assert.Null(FuzzyMatch.Score("xyz", "New session"));
        Assert.Null(FuzzyMatch.Score("sn", "New"));
        Assert.NotNull(FuzzyMatch.Score("NS", "new session"));

        // Word starts beat letters inside words; a run beats scattered letters; a prefix beats the same letters later.
        Assert.True(FuzzyMatch.Score("ns", "New session") > FuzzyMatch.Score("ns", "Nested sessions"));
        Assert.True(FuzzyMatch.Score("set", "Settings") > FuzzyMatch.Score("set", "Show or hide the session panel"));
        Assert.True(FuzzyMatch.Score("model", "Models") > FuzzyMatch.Score("model", "Switch model…"));
        Assert.True(FuzzyMatch.Score("tidy", "Tidy the notes") > FuzzyMatch.Score("tidy", "Port the tidy-up tests"));

        // A word starts where a word of the text starts, or is found whole: letters scattered through other words do not match.
        Assert.Null(FuzzyMatch.Score("theme", "Switch model… No model"));
        Assert.NotNull(FuzzyMatch.Score("arse", "Fix the parser"));

        // Every word of the query must be found, in order.
        Assert.NotNull(FuzzyMatch.Score("hide panel", "Show or hide the session panel"));
        Assert.Null(FuzzyMatch.Score("panel hide", "Show or hide the session panel"));
    }

    [Fact]
    public void With_no_query_what_waits_for_you_comes_first_then_the_newest_sessions_then_the_commands()
    {
        var palette = new PaletteViewModel();
        SessionItem[] sessions = [.. Enumerable.Range(1, 9).Select(static index => Session("ses_" + index, "Session " + index)), Session("ses_old", "Waiting since long ago", run: "needsApproval") with { SessionId = "ses_0" }];
        sessions = [sessions[^1], .. sessions[..^1]];

        palette.Open(sessions, Commands);

        Assert.Equal("Waiting since long ago", palette.Results[0].Title);
        Assert.Equal("Approval", palette.Results[0].Trailing);
        Assert.Equal(["Session 9", "Session 8", "Session 7", "Session 6", "Session 5", "Session 4"], palette.Results.Skip(1).Take(PaletteViewModel.RecentSessions).Select(static entry => entry.Title), StringComparer.Ordinal);
        Assert.Equal(Commands, palette.Results.Skip(1 + PaletteViewModel.RecentSessions));
        Assert.Equal(0, palette.SelectedIndex);
    }

    [Fact]
    public void A_query_finds_sessions_by_title_or_workspace_and_commands_by_their_words_best_first()
    {
        var palette = new PaletteViewModel();
        palette.Open([Session("ses_1", "Tidy the notes", workspace: "notes"), Session("ses_2", "Fix the parser's error codes", workspace: "ag1")], Commands);

        palette.Query = "tidy";
        Assert.Equal("Tidy the notes", palette.Selected?.Title);

        palette.Query = "ag1";
        Assert.Equal("Fix the parser's error codes", Assert.Single(palette.Results).Title);

        palette.Query = "ns";
        Assert.Equal("New session", palette.Results[0].Title);

        palette.Query = "theme";
        Assert.Equal("Theme: Light", palette.Results[0].Title);

        palette.Query = "toggle";
        Assert.Equal(["Show or hide the sidebar", "Show or hide the session panel"], palette.Results.Select(static entry => entry.Title), StringComparer.Ordinal);

        palette.Query = "zzz";
        Assert.True(palette.IsEmpty);
        Assert.Equal((-1, (PaletteEntry?)null), (palette.SelectedIndex, palette.Selected));
        Assert.Equal("Nothing matches “zzz”.", palette.EmptyText);
    }

    [Fact]
    public void Up_and_down_wrap_a_page_stops_at_an_end_and_the_list_holds_what_was_there_when_it_opened()
    {
        var palette = new PaletteViewModel();
        var sessions = new List<SessionItem> { Session("ses_1", "One") };
        palette.Open(sessions, Commands);
        int count = palette.Results.Count;

        palette.Move(-1);
        Assert.Equal(count - 1, palette.SelectedIndex);
        palette.Move(1);
        Assert.Equal(0, palette.SelectedIndex);
        palette.Move(8);
        Assert.Equal(count - 1, palette.SelectedIndex);
        palette.Move(-8);
        Assert.Equal(0, palette.SelectedIndex);
        palette.MoveTo(first: false);
        Assert.Equal(count - 1, palette.SelectedIndex);

        // A session the Host lists while the palette is open does not move the results under the pointer.
        sessions.Add(Session("ses_2", "Two"));
        palette.Query = "o";
        Assert.DoesNotContain(palette.Results, static entry => string.Equals(entry.Title, "Two", StringComparison.Ordinal));

        // Opening again starts afresh, with what holds then.
        palette.Open(sessions, Commands);
        Assert.Equal((string.Empty, 0), (palette.Query, palette.SelectedIndex));
        Assert.Contains(palette.Results, static entry => string.Equals(entry.Title, "Two", StringComparison.Ordinal));
    }

    [Fact]
    public void A_sessions_entry_says_its_name_workspace_and_what_it_waits_for_and_is_named_for_a_screen_reader()
    {
        PaletteEntry entry = PaletteEntry.Of(Session("ses_1", string.Empty, workspace: "notes", run: "reviewRequired"));

        Assert.Equal(("New session", "notes", "Review", "palette.item.ses_1", true), (entry.Title, entry.Detail, entry.Trailing, entry.AutomationId, entry.IsSession));
        Assert.Equal("New session, notes, Review", entry.AccessibleName);
        Assert.Equal("Running", PaletteEntry.Of(Session("ses_2", "A", run: "running")).Trailing);
        Assert.Equal("palette.item.settings", Commands[3].AutomationId);
    }

    private static SessionItem Session(string id, string title, string workspace = "notes", string run = "idle") =>
        new(id, "wsp_" + workspace, "active", Tainted: false, Mode: null, Run: run, WorkspaceName: workspace, Heading: title.Length > 0 ? title : null);
}
