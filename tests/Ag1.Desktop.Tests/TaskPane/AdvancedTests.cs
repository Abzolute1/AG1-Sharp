using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The Advanced tab's event and the Plans tab's plan text (plan revision 81, design notes C26): each read
/// from a real Host when asked; and a payload's hostile characters shown as escapes.
/// </summary>
public sealed class AdvancedTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_plan_is_read_from_the_host_with_its_text_and_an_event_with_its_payload()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("p1", "submit_plan", """{"op":"add","items":[{"text":"Read them.","produces":["notes.txt"],"check":"findstr a notes.txt"},{"text":"Sort them.","produces":["notes.txt"],"check":"node sort.js","after":["S1"]}]}""")),
            ModelScript.Call(("p2", "submit_plan", """{"op":"decide","text":"Notes stay one a line."}""")),
            ModelScript.Call(("p3", "submit_plan", """{"op":"submit","title":"Tidy the notes"}""")),
            ModelScript.Say("Planned.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Mode: GoalModes.PlanFirst));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        TaskViewModel pane = shell.TaskPane!;
        await pane.Journal.LoadAsync(TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, _ => ui.Read(() => pane.Journal.Plans.Count == 1 && !pane.Journal.IsReading), TestContext.Current.CancellationToken);

        (string plan, HistoryRow submitted) = ui.Read(() => (pane.Journal.Plans[0].Key, pane.Journal.Events.First(static row => string.Equals(row.Words, "Goal plan submitted", StringComparison.Ordinal))));
        await pane.Plan.ShowAsync(plan, TestContext.Current.CancellationToken);
        await pane.Inspector.ShowAsync(submitted.Seq, TestContext.Current.CancellationToken);

        Assert.Equal(("Tidy the notes", "Accepted by the owner."), (pane.Plan.Title, pane.Plan.StateWords));
        Assert.Equal(
            [new PlanStepLine("S1: Read them.", "produces: notes.txt\ncheck: findstr a notes.txt", string.Empty, false), new PlanStepLine("S2: Sort them.", "produces: notes.txt\nafter: S1\ncheck: node sort.js", string.Empty, false)],
            pane.Plan.Steps);
        Assert.Equal((string.Empty, false), (pane.Plan.RevisionWords, pane.Plan.HasRevision));
        Assert.Equal(["D1: Notes stay one a line."], pane.Plan.Decisions);
        Assert.Empty(pane.Plan.Risks);
        Assert.Equal((true, true, false, false, false), (pane.Plan.HasPlan, pane.Plan.HasDecisions, pane.Plan.HasRisks, pane.Plan.HasVerification, pane.Plan.HasProblem));
        Assert.Equal(("goal.plan_submitted", true, false), (pane.Inspector.Type, pane.Inspector.HasEvent, pane.Inspector.IsEmpty));
        Assert.Contains("\"planId\": \"pln_", pane.Inspector.Payload, StringComparison.Ordinal);
        Assert.Contains("Schema version", pane.Inspector.Facts, StringComparison.Ordinal);

        await pane.Inspector.ShowAsync(long.MaxValue - 1, TestContext.Current.CancellationToken);
        Assert.Equal((false, true), (pane.Inspector.HasEvent, pane.Inspector.HasProblem));
        await pane.Plan.ShowAsync("pln_0000000000000000000000000000dead", TestContext.Current.CancellationToken);
        Assert.Equal((false, true), (pane.Plan.HasPlan, pane.Plan.HasProblem));
    }

    [Fact]
    public void A_payloads_control_and_format_characters_are_escaped_and_the_rest_is_kept()
    {
        using JsonDocument document = JsonDocument.Parse("{\"text\":\"a\\u202Eb\\u200Dc <tag> é\\tz\",\"n\":1}");

        (string text, bool cut) = EventInspector.Format(document.RootElement);

        Assert.False(cut);
        Assert.Contains("a\\u202eb\\u200dc <tag> é\\tz", text, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202E', text);
        Assert.DoesNotContain('\r', text);
        Assert.Contains("\n  \"n\": 1", text, StringComparison.Ordinal);
        Assert.All(text, static c => Assert.True(c == '\n' || !char.IsControl(c)));
    }

    [Fact]
    public void A_long_payload_is_cut_and_a_character_outside_the_basic_plane_is_written_as_its_escapes()
    {
        using JsonDocument big = JsonDocument.Parse("\"" + new string('a', EventInspector.MaxPayloadLength + 10) + "\"");
        (string text, bool cut) = EventInspector.Format(big.RootElement);
        Assert.Equal((EventInspector.MaxPayloadLength, true), (text.Length, cut));

        using JsonDocument face = JsonDocument.Parse("\"smile \ud83d\ude00\"");
        (string shown, bool short_) = EventInspector.Format(face.RootElement);
        Assert.False(short_);
        Assert.DoesNotContain(shown, static c => char.IsSurrogate(c));
    }

    [Fact]
    public void A_named_step_keeps_its_name_shows_its_cancellation_or_its_last_check_and_an_older_step_is_numbered()
    {
        IReadOnlyList<PlanStepLine> lines = PlanStepLine.Of(
            ["S1: Read.\ncheck: findstr a x", "S2: Sort.\nafter: S1", "S3: Archive.\ncancelled: kept in place", "S4: Test.\ncancelled: "],
            ["S1: passed", "S2: failed", "S3: passed"]);
        IReadOnlyList<PlanStepLine> older = PlanStepLine.Of(["Read them.", "Sort them."], null);

        Assert.Equal(
            [
                new PlanStepLine("S1: Read.", "check: findstr a x", "Check passed", false),
                new PlanStepLine("S2: Sort.", "after: S1", "Check failed", false),
                new PlanStepLine("S3: Archive.", string.Empty, "Cancelled: kept in place", true),
                new PlanStepLine("S4: Test.", string.Empty, "Cancelled", true),
            ],
            lines);
        Assert.Equal(("S3: Archive. Cancelled: kept in place", false), (lines[2].AccessibleName, lines[2].HasDetails));
        Assert.Equal(["1. Read them.", "2. Sort them."], older.Select(static line => line.Head), StringComparer.Ordinal);
        Assert.All(older, static line => Assert.False(line.HasStatus || line.HasDetails));
    }

    [Fact]
    public void A_plans_state_reads_in_words()
    {
        PlanId plan = PlanId.Parse("pln_0000000000000000000000000000beef");
        Assert.Equal("Waiting for the owner's answer.", PlanPane.WordsOf(new PlanBody(plan, "t", [], [], [], PlanStates.Submitted)));
        Assert.Equal("Rejected by the owner.", PlanPane.WordsOf(new PlanBody(plan, "t", [], [], [], PlanStates.Rejected)));
        Assert.Equal("Rejected: the approval expired", PlanPane.WordsOf(new PlanBody(plan, "t", [], [], [], PlanStates.Rejected, "the approval expired")));
        Assert.Equal("Accepted by the owner.", PlanPane.WordsOf(new PlanBody(plan, "t", [], [], [], PlanStates.Accepted)));
    }
}
