using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Tests.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: the ladder of §7.12.3 against the real compiler. A thinking block is
/// bound to the conversation before it and, through a chain, to the blocks before it: blocks may be removed from the
/// front (oldest first) or the back, never from the middle, or every later block is void. And a lease that the
/// compiler grants keeps its result in view: the tail tells the model the lease holds.
/// </summary>
public sealed class LadderAuditTests
{
    private static readonly Dictionary<long, Rung> NoLedger = [];

    [Fact]
    public void R3_drops_reasoning_oldest_first_so_no_answer_that_keeps_its_reasoning_comes_before_one_that_lost_it()
    {
        var branch = new Branches();
        for (int turn = 0; turn < 8; turn++)
        {
            branch.User($"Task {turn}.").Say($"Answer {turn}.", thinking: Branches.Text(4_800, 't'));
        }

        CompileOptions options = Branches.Options(20_000);
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // Some reasoning was dropped and some kept: the case where the order matters.
        Assert.Contains(result.Reductions, static entry => entry.Rung == Rung.ThinkingDropped);
        bool[] kept = [.. result.Projection.OfType<AssistantMessage>().Select(static answer => answer.Blocks.Any(static block => block is ThinkingBlock))];
        Assert.Contains(true, kept);

        // The answers that lost their reasoning are a leading run of the answers that had it.
        int firstKept = Array.IndexOf(kept, true);
        Assert.True(kept.Skip(firstKept).All(static one => one), $"reasoning kept, dropped: {string.Concat(kept.Select(static one => one ? 'K' : 'd'))}");
    }

    [Fact]
    public void A_leased_result_is_sent_whole_while_its_lease_is_granted()
    {
        // A shell log of 30,000 bytes, above shell's budget of 24 KiB but well inside the lease budget of a 200,000 window.
        var branch = new Branches().User("Run the build.").Round("shell", 30_000, leased: true).Say("Built.");
        for (int turn = 0; turn < 15; turn++)
        {
            branch.User($"Next {turn}.").Round("read", 24_000).Say("ok");
        }

        CompileOptions options = Branches.Options(200_000);
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);
        ResultItem leased = branch.Items.OfType<ResultItem>().Single(static item => item.Leased);

        Assert.True(options.FixedTokens + result.Stats.TokensBefore > options.Budget.Target, "the conversation is not under pressure");
        Assert.True(result.Stats.LeasedTokens > 0, "the compiler did not grant the lease");
        string shown = result.Projection.OfType<ToolResultMessage>().Single(message => string.Equals(message.ToolCallId, leased.CallId, StringComparison.Ordinal)).Content;
        Assert.Equal(leased.Message.Content, shown);
    }
}
