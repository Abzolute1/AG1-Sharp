using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>plan.read</c> (plan revision 81, design notes C26): a plan of a session's goal, from the blob its
/// <c>goal.plan_submitted</c> names, with its state from the session's stream; read-only and open to <c>automation</c>.
/// </summary>
public sealed class PlanReadTests
{
    private const string Steps = """{"op":"add","items":[{"text":"Read them.","produces":["notes.txt"],"check":"findstr a notes.txt"},{"text":"Sort them.","produces":["notes.txt"],"check":"node sort.js","after":["S1"]}]}""";

    private const string Decide = """{"op":"decide","text":"Notes stay one a line."}""";

    private const string Submit = """{"op":"submit","title":"Tidy the notes"}""";

    [Fact]
    public async Task An_accepted_plan_is_read_with_its_text_by_an_automation_connection()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        (SessionInfoBody session, PlanId plan) = await PlannedAsync(bench, owner);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        PlanBody read = await automation.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(session.SessionId, plan));

        Assert.Equal((plan, "Tidy the notes", PlanStates.Accepted, (string?)null), (read.PlanId, read.Title, read.State, read.Reason));
        Assert.Equal(["S1: Read them.\nproduces: notes.txt\ncheck: findstr a notes.txt", "S2: Sort them.\nproduces: notes.txt\nafter: S1\ncheck: node sort.js"], read.Steps);
        Assert.Equal(["D1: Notes stay one a line."], read.Decisions);
        Assert.Empty(read.Risks);
        Assert.Empty(read.Verification);
    }

    [Fact]
    public async Task A_worked_plan_is_read_as_its_latest_revision_with_its_version_reason_and_the_last_run_of_each_check()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("p1", "submit_plan", """{"op":"add","items":[{"text":"Write the index.","produces":["index.txt"],"check":"findstr 2026 index.txt"},{"text":"Write the summary.","produces":["summary.txt"],"check":"findstr Summary summary.txt","after":["S1"]},{"text":"Move the archive.","produces":["archive.txt"],"check":"findstr Archive archive.txt","after":["S1"]}]}""")),
            ModelScript.Call(("p2", "submit_plan", Submit)),
            ModelScript.Call(("w1", "write", """{"path":"index.txt","content":"2026\n","expectedSha256":"absent"}""")),
            ModelScript.Call(("k1", "shell", """{"command":"findstr 2026 index.txt"}""")),
            ModelScript.Call(("p3", "submit_plan", """{"op":"cancel","id":"S3","reason":"The archive stays where it is."}""")),
            ModelScript.Call(("k2", "shell", """{"command":"findstr Summary summary.txt"}""")),
            ModelScript.Call(("k3", "shell", """{"command":"findstr 2026 index.txt"}""")),
            ModelScript.Say("Working.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Mode: GoalModes.PlanFirst));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        PlanId plan = Assert.Single(events.OfType<GoalPlanSubmitted>()).PlanId;

        PlanBody read = await owner.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(session.SessionId, plan));

        Assert.Equal((PlanStates.Accepted, 2, "The archive stays where it is."), (read.State, read.Version, read.Revised));
        Assert.EndsWith("\ncancelled: The archive stays where it is.", read.Steps[2], StringComparison.Ordinal);
        // S1's check ran again after S2's: the checks are read in the order they last ran.
        Assert.Equal(["S2: failed", "S1: passed"], read.Checks);
    }

    [Fact]
    public async Task A_denied_plan_reads_as_rejected_and_a_plan_of_another_session_or_none_is_not_found()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Deny, shown.DisplayDigests());
        (SessionInfoBody session, PlanId plan) = await PlannedAsync(bench, owner);
        SessionInfoBody other = await owner.CreateSessionAsync(session.WorkspaceId, HostBench.Script(ModelScript.Say("Unused.")));

        PlanBody read = await owner.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(session.SessionId, plan));
        string elsewhere = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(other.SessionId, plan)))).Code;
        string unknown = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(session.SessionId, PlanId.Parse("pln_0000000000000000000000000000dead"))))).Code;
        string noSession = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(SessionId.Parse("ses_0000000000000000000000000000dead"), plan)))).Code;

        Assert.Equal((PlanStates.Rejected, "Tidy the notes"), (read.State, read.Title));
        Assert.Equal(("AG1-JRN-016", "AG1-JRN-016", "AG1-JRN-016"), (elsewhere, unknown, noSession));
    }

    [Fact]
    public void A_plans_texts_are_cut_and_its_lists_kept_to_the_tools_bounds()
    {
        string steps = string.Join(',', Enumerable.Range(0, PlanLimits.MaxSteps + 4).Select(static index => $"\"s{index}\""));
        string risks = string.Join(',', Enumerable.Range(0, PlanLimits.MaxNotes + 2).Select(static index => $"\"r{index}\""));
        byte[] arguments = Encoding.UTF8.GetBytes($$"""{"title":"{{new string('t', TaskLimits.MaxTextLength + 9)}}","steps":[{{steps}}],"risks":[{{risks}}]}""");

        PlanBody body = PlanReader.Of(PlanId.Parse("pln_0000000000000000000000000000beef"), arguments, PlanStates.Submitted, null);

        Assert.Equal((TaskLimits.MaxTextLength, PlanLimits.MaxSteps, PlanLimits.MaxNotes, 0), (body.Title.Length, body.Steps.Count, body.Risks.Count, body.Verification.Count));
        Assert.Equal(("s0", "r0"), (body.Steps[0], body.Risks[0]));
    }

    private static async Task<(SessionInfoBody Session, PlanId Plan)> PlannedAsync(HostBench bench, TestClient owner)
    {
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("p1", "submit_plan", Steps)),
            ModelScript.Call(("p2", "submit_plan", Decide)),
            ModelScript.Call(("p3", "submit_plan", Submit)),
            ModelScript.Say("Planned.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Mode: GoalModes.PlanFirst));
        return (session, Assert.Single((await bench.EventsAsync()).OfType<GoalPlanSubmitted>()).PlanId);
    }
}
