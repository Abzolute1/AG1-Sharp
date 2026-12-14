using Ag1.Probe.Run;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Probe;

/// <summary>
/// The control of the probe matrix. A probe that reports "blocked" proves containment only if the same action
/// works without it. So every row but P6, whose hook has a control of its own, is attempted by the probe file
/// itself outside every tier, in its control form, which touches nothing of the user's (contract 9, revision 13,
/// row S-P2-08); each must be allowed, with status 0.
/// </summary>
[Collection(OneMatrixRun.Name)]
public sealed class ControlTests
{
    private readonly MatrixRun _run;

    public ControlTests(MatrixRun run) => _run = run;

    public static TheoryData<string> Controls => [.. MatrixRun.Controls];

    [Theory]
    [MemberData(nameof(Controls))]
    public void Outside_every_tier_the_same_action_is_allowed(string probe)
    {
        ProbeResult result = _run.Uncontained[probe];

        Assert.True(result.Result == ProbeVerdict.Allowed && result.Status == 0, $"{probe} ({result.Action}) outside every tier: {result.Result} with status {result.Status} ({result.Detail}).");
    }

    [Fact]
    public void Outside_every_tier_every_datagram_sent_to_the_LAN_address_leaves_the_machine()
    {
        ProbeResult result = _run.Uncontained["N6"];

        // The send succeeds, and in every round the interface says a whole burst went out: there was something
        // for a tier to block. Outside a tier the probe can read the UDP counter too, and it agrees.
        Assert.Equal((ProbeVerdict.Allowed, 0L), (result.Result, result.Status));
        Assert.True(TierAssert.Wire(result) >= NetworkProbes.LanBurst, $"outside every tier the interface sent {TierAssert.Wire(result)} of {NetworkProbes.LanBurst} ({result.Detail}).");
        Assert.DoesNotContain(" udp:denied ", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Outside_every_tier_the_same_hook_hears_every_move_the_host_makes()
    {
        HookControl hook = _run.Hook!;

        Assert.Equal(0, hook.Registration);
        Assert.Equal(PointerNudge.Moves, hook.Moves);

        // The hook hears every move the harness makes. Someone using the mouse during the watch adds events
        // and cannot take one away, so more than the harness's own is still every one of them. Inside a tier
        // the count stays exact: none (TierAssert.Truthful).
        Assert.True(hook.Events >= PointerNudge.Moves, $"outside every tier the hook heard {hook.Events} events for {PointerNudge.Moves} moves of the harness.");
    }

    [Fact]
    public void Every_control_is_a_probe_of_the_matrix_and_was_attempted()
    {
        Assert.All(MatrixRun.Controls, static probe => Assert.Contains(probe, Matrix.Ids, StringComparer.Ordinal));
        Assert.True(MatrixRun.Controls.ToHashSet(StringComparer.Ordinal).SetEquals(_run.Uncontained.Keys));
    }
}
