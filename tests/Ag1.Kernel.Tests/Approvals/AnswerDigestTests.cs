using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Approvals;

/// <summary>
/// Design spec AC-3.05, §7.10 rule 6: an answer is accepted only when it carries the digest of the action that
/// is pending. A yes for another action approves nothing.
/// </summary>
public sealed class AnswerDigestTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_yes_that_carries_another_actions_digest_is_rejected_and_nothing_runs()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""")),
            ModelScript.Say("Done."));
        bench.Presenter.ApproveAnotherAction(Sha256Digest.Compute("some other action"u8));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("write it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal("AnswerDigestMismatch", events.OfType<OpDenied>().Single().Reason);
        Assert.Single(events.OfType<ApprovalDenied>());
        Assert.Empty(events.OfType<ApprovalGranted>());
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
    }
}
