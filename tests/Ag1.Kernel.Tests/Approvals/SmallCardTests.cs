using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Approvals;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Approvals;

/// <summary>
/// The owner's "Approval cards" (their decision of 2026-12-13): with Small, an approval whose answer truthfully lists fewer of the fields
/// as displayed in full, possibly none, is accepted, and <c>approval.granted</c> records that it came from the small card; with Full, and
/// for a Kernel nobody configured, it is refused as before (rule 1, SI-09). A list that names what the question did not hold is refused
/// either way, and the digest binding is unchanged.
/// </summary>
public sealed class SmallCardTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(KernelBench Bench, IReadOnlyList<EventPayload> Events, ApprovalView View)> RunAsync(Func<bool>? small, Func<ApprovalView, IReadOnlyList<Sha256Digest>?> displayed)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done."));
        bench.Options = bench.Options with { SmallApprovals = small };
        bench.Presenter.Then((view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve, displayed(view))));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("write it", Ct);
        return (bench, await bench.EventsAsync(session.SessionId), Assert.Single(bench.Presenter.Shown));
    }

    private static bool Small() => true;

    private static bool Full() => false;

    [Fact]
    public async Task With_small_cards_an_approval_that_showed_no_field_in_full_runs_and_is_recorded_as_from_the_small_card()
    {
        (KernelBench bench, IReadOnlyList<EventPayload> events, ApprovalView view) = await RunAsync(Small, static _ => []);
        await using (bench)
        {
            Assert.True(view.Small);
            Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
            Assert.True(Assert.Single(events.OfType<ApprovalGranted>()).Small);
            Assert.Single(events.OfType<ApprovalConsumed>());
        }
    }

    [Fact]
    public async Task With_small_cards_an_approval_from_the_opened_card_is_recorded_as_shown_in_full()
    {
        (KernelBench bench, IReadOnlyList<EventPayload> events, _) = await RunAsync(Small, ScriptedApprovalPresenter.Displayed);
        await using (bench)
        {
            Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
            Assert.Null(Assert.Single(events.OfType<ApprovalGranted>()).Small);
        }
    }

    [Fact]
    public async Task With_small_cards_a_part_of_the_fields_in_their_order_is_accepted()
    {
        (KernelBench bench, IReadOnlyList<EventPayload> events, _) = await RunAsync(Small, static view => [ApprovalField.Reported(view.Fields)[^1]]);
        await using (bench)
        {
            Assert.True(Assert.Single(events.OfType<ApprovalGranted>()).Small);
        }
    }

    public static TheoryData<string> Untrue => new() { "another field", "twice", "out of order", "nothing reported" };

    [Theory]
    [MemberData(nameof(Untrue))]
    public async Task With_small_cards_an_account_of_what_was_shown_that_is_not_true_approves_nothing(string untrue)
    {
        (KernelBench bench, IReadOnlyList<EventPayload> events, _) = await RunAsync(Small, view =>
        {
            IReadOnlyList<Sha256Digest> all = ApprovalField.Reported(view.Fields);
            return untrue switch
            {
                "another field" => [new ApprovalField("Path", "elsewhere.txt").DisplayDigest],
                "twice" => [all[0], all[0]],
                "out of order" => [all[1], all[0]],
                _ => null,
            };
        });
        await using (bench)
        {
            Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
            Assert.Equal("NotFullyDisplayed", events.OfType<OpDenied>().Single().Reason);
            Assert.Empty(events.OfType<ApprovalGranted>());
        }
    }

    [Fact]
    public async Task With_full_cards_an_approval_from_the_small_card_approves_nothing_as_before()
    {
        (KernelBench bench, IReadOnlyList<EventPayload> events, ApprovalView view) = await RunAsync(Full, static _ => []);
        await using (bench)
        {
            Assert.False(view.Small);
            Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
            Assert.Equal("NotFullyDisplayed", events.OfType<OpDenied>().Single().Reason);
            Assert.Empty(events.OfType<ApprovalGranted>());
        }
    }

    [Fact]
    public async Task With_full_cards_the_opened_card_approves_and_a_kernel_nobody_configured_asks_for_full_cards()
    {
        (KernelBench full, IReadOnlyList<EventPayload> fullEvents, _) = await RunAsync(Full, ScriptedApprovalPresenter.Displayed);
        (KernelBench bare, IReadOnlyList<EventPayload> bareEvents, ApprovalView bareView) = await RunAsync(null, static _ => []);
        await using (full)
        await using (bare)
        {
            Assert.Null(Assert.Single(fullEvents.OfType<ApprovalGranted>()).Small);
            Assert.False(bareView.Small);
            Assert.Equal("NotFullyDisplayed", bareEvents.OfType<OpDenied>().Single().Reason);
        }
    }
}
