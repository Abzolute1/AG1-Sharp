using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The rebuilt shell's view-model pieces (plan revision 88, design notes C33): the access picker's choices,
/// the sidebar's groups and rows, and the changes gathered for the right panel.
/// </summary>
public sealed class ShellLayoutTests
{
    [Fact]
    public void The_access_picker_offers_Plan_and_the_policys_three_modes_and_says_which_holds()
    {
        // v11, stage D: today's three modes under honest names (autonomous is no longer called "Bypass permissions", which it is not:
        // it stays contained and still asks before a new site), then Plan.
        Assert.Equal(["read-only", "interactive", "autonomous", "plan", "goal"], AccessLevel.Offered.Select(static level => level.Key), StringComparer.Ordinal);
        Assert.Equal(["Read only", "Ask for permission", "Act without asking", "Plan", "Goal"], AccessLevel.Offered.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal([true, true, true, false, false], AccessLevel.Offered.Select(static level => level.IsMode));
        Assert.Equal("Ask for permission", AccessLevel.LabelOf("interactive", plan: false));
        Assert.Equal("Plan", AccessLevel.LabelOf("interactive", plan: true));
        Assert.Equal("Goal", AccessLevel.LabelOf("interactive", AccessLevel.GoalKey));
        Assert.Equal("Ask for permission", AccessLevel.LabelOf("interactive", next: null));
        Assert.Equal("Act without asking", AccessLevel.LabelOf("autonomous", plan: false));
        Assert.Equal(string.Empty, AccessLevel.LabelOf("unknown", plan: false));
        Assert.Contains("asks for new sites", AccessLevel.Offered[2].Description, StringComparison.Ordinal);
        Assert.Equal("composer.access.read-only", AccessLevel.Offered[0].AutomationId);
    }

    [Fact]
    public void The_access_menu_is_made_from_the_modes_the_Host_offers_and_never_offers_one_it_does_not()
    {
        // The levels the owner decided appear once the Host offers them, each under its own name; until then none of them is offered.
        Assert.DoesNotContain(AccessLevel.Offered, static level => level.Key is "standard" or "full-access" or "locked-down");
        IReadOnlyList<AccessLevel> later = AccessLevel.For(["locked-down", "standard", "full-access", "something-new"]);
        Assert.Equal(["Standard", "Full access", "Locked down", "Plan", "Goal"], later.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal(["Plan", "Goal"], AccessLevel.For([]).Select(static level => level.Label), StringComparer.Ordinal);
        Assert.All(AccessLevel.All, static level => Assert.False(string.IsNullOrWhiteSpace(level.Description)));
    }

    [Fact]
    public void Sessions_are_grouped_by_workspace_newest_first_and_say_their_state_in_words()
    {
        // v11, stage C: the Host lists sessions oldest first; the sidebar shows the newest first, in its workspace's group, and the
        // workspace whose newest session is newest first.
        SessionItem[] sessions =
        [
            Item("ses_1", "notes", run: "running"),
            Item("ses_2", "ag1", run: "needsApproval", workspaceId: "wsp_2"),
            Item("ses_3", "notes", state: "closed"),
            Item("ses_4", string.Empty, workspaceId: "wsp_9"),
        ];
        var grouped = new SessionGroups();

        grouped.Reconcile(sessions, DateTimeOffset.UnixEpoch);
        System.Collections.ObjectModel.ObservableCollection<SessionGroup> groups = grouped.Groups;

        Assert.Equal(["wsp_9", "notes", "ag1"], groups.Select(static group => group.Name), StringComparer.Ordinal);
        Assert.Equal(["ses_3", "ses_1"], groups[1].Select(static row => row.SessionId), StringComparer.Ordinal);
        Assert.Equal("2", groups[1].CountText);
        Assert.Equal(("Running", false), (sessions[0].StateLine, sessions[0].NeedsOwner));
        Assert.Equal(("Needs your approval", true), (sessions[1].StateLine, sessions[1].NeedsOwner));
        Assert.Equal("Closed", sessions[2].StateLine);
        Assert.Equal("Idle", sessions[3].StateLine);
        Assert.Equal(("Waits for your review", true), ((sessions[0] with { Run = "reviewRequired" }).StateLine, (sessions[0] with { Run = "reviewRequired" }).NeedsOwner));
        Assert.Equal("Paused when the app closed", (sessions[0] with { Run = "idle", State = "suspended" }).StateLine);
        Assert.Equal("Stalled", (sessions[0] with { Run = "stalled" }).StateLine);
    }

    [Fact]
    public void The_changes_of_a_sessions_turns_are_gathered_per_file_with_their_counts_summed()
    {
        TurnItem[] turns =
        [
            Turn("t1", new ChangeRow("NOTES.md", "modified", 1, 10, 2), new ChangeRow("a.md", "created", 1, 4, 0)),
            Turn("t2", new ChangeRow("NOTES.md", "modified", 1, 4, 3)),
            Turn("t3", new ChangeRow("a.md", "modified", 1, null, null)),
            Turn("t4"),
        ];

        IReadOnlyList<ChangeRow> totals = ChangeTotals.Of(turns);

        Assert.Equal(["NOTES.md", "a.md"], totals.Select(static row => row.Path), StringComparer.Ordinal);
        Assert.Equal(("modified", 2, 14, 5), (totals[0].Kind, totals[0].Changes, totals[0].Added, totals[0].Removed));
        Assert.Equal(("modified", 2, (int?)null, (int?)null), (totals[1].Kind, totals[1].Changes, totals[1].Added, totals[1].Removed));
        Assert.Empty(ChangeTotals.Of([]));
    }

    [Fact]
    public void A_session_is_named_by_the_Hosts_title_and_its_row_says_how_long_ago_it_was_active()
    {
        // C34: the title before the workspace's name; the time since its last event after its state.
        var now = new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
        SessionItem titled = Item("ses_1", "notes", run: "running") with { Heading = "Tidy the notes", LastActivityUtc = now.AddMinutes(-4) };

        Assert.Equal("Tidy the notes", titled.DisplayName);
        Assert.Equal("notes", (titled with { Heading = null }).DisplayName);
        Assert.Equal("Running · 4 min", titled.StateLineAt(now));
        Assert.Equal("Running", (titled with { LastActivityUtc = null }).StateLineAt(now));
        Assert.Equal(
            ["just now", "59 min", "2 h", "yesterday", "3 days"],
            new[] { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(150), TimeSpan.FromHours(30), TimeSpan.FromDays(3.5) }.Select(SessionItem.Ago),
            StringComparer.Ordinal);
    }

    private static SessionItem Item(string id, string workspace, string run = "idle", string state = "active", string workspaceId = "wsp_1") =>
        new(id, workspaceId, state, Tainted: false, Mode: null, Run: run, WorkspaceName: workspace);

    private static TurnItem Turn(string id, params ChangeRow[] changes) =>
        new(id, 1, "prompt", PromptTruncated: false, [], Outcome: null, EndedSeq: null, Changes: changes.Length == 0 ? null : changes);
}
