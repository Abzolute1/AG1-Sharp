using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Policy;

/// <summary>
/// Design spec AC-3.15, §7.6 F-7: with nobody attached to answer, an action that would ask is denied, and the
/// turn reports that it was held back for that reason alone.
/// </summary>
public sealed class HeadlessTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_nobody_to_ask_an_action_that_would_ask_is_denied_and_the_turn_says_so()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("I could not write the file."));
        bench.Presenter.IsAttached = false;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, true), (result.Outcome, result.BlockedOnApproval));
        Assert.Equal(nameof(DenyReason.Headless), events.OfType<OpDenied>().Single().Reason);
        Assert.Empty(events.OfType<ApprovalRequested>());
        Assert.Empty(bench.Presenter.Shown);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Contains(
            RequestText.ErrorLine(ErrorCodes.ActionDenied, "This needs the user's yes and nobody was there to answer, so it did not run. Trying again will not help; go on with what runs unasked, and say what is left."),
            bench.Model.Requests[1].ToolResults().Single().Content,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_nobody_to_ask_what_needs_no_question_still_runs()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), ModelScript.Say("Read."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.IsAttached = false;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("read it", Ct);

        Assert.Equal((TurnOutcome.EndTurn, false), (result.Outcome, result.BlockedOnApproval));
        Assert.Single(FreshnessChecks.Without(await bench.EventsAsync(session.SessionId)).OfType<OpSucceeded>());
    }

    [Fact]
    public async Task In_autonomous_mode_nobody_needs_to_be_there_for_a_write()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Written."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.IsAttached = false;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, false), (result.Outcome, result.BlockedOnApproval));
        Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
        Assert.All(events.OfType<OpAuthorized>(), static authorized => Assert.Equal(AuthorizationBasis.Policy, authorized.Basis));
    }

    [Fact]
    public async Task In_read_only_mode_a_write_is_denied_without_a_question()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("I may not."));
        await bench.SetModeAsync(SessionMode.ReadOnly);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, false), (result.Outcome, result.BlockedOnApproval));
        Assert.Equal(nameof(DenyReason.ReadOnlyMode), events.OfType<OpDenied>().Single().Reason);
        Assert.Empty(bench.Presenter.Shown);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Contains("mode: read-only", bench.Model.Requests[0].Tail(), StringComparison.Ordinal);
    }
}
