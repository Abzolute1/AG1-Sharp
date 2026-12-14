using Ag1.Domain.Canonical;

namespace Ag1.Fuzz.Corpus;

/// <summary>
/// How <c>ag1s-fuzz</c> starts and judges a run (plan revision 69, design notes C4): a target's
/// declared exception is an expected end, thrown at the call or in its task; anything else leaves with its own exception;
/// a task that has not ended when the target returns is reported, never waited for. Every committed seed of every target
/// has ended when its target returns, which is what lets the runner wait for nothing.
/// </summary>
public sealed class RunEndTests
{
    [Fact]
    public void A_run_that_returned_ends_quietly()
    {
        RunEnd.Settle(Targets.Named("canonical-json"), RunEnd.Start(Targets.Named("canonical-json"), "{\"a\":1}"u8.ToArray()));
    }

    [Fact]
    public void A_declared_exception_thrown_at_the_call_is_an_expected_end()
    {
        FuzzTarget canonical = Targets.Named("canonical-json");

        Task run = RunEnd.Start(canonical, "{"u8.ToArray());

        Assert.IsType<CanonicalJsonException>(run.Exception?.InnerException);
        RunEnd.Settle(canonical, run);
    }

    [Fact]
    public void A_declared_exception_in_the_task_is_an_expected_end()
    {
        var target = new FuzzTarget("declared", static _ => Task.FromException(new CanonicalJsonException("refused")), typeof(CanonicalJsonException));

        RunEnd.Settle(target, RunEnd.Start(target, []));
    }

    [Fact]
    public void Any_other_exception_leaves_as_itself_whether_thrown_at_the_call_or_in_the_task()
    {
        var atCall = new FuzzTarget("at-call", static _ => throw new FuzzFindingException("property"), typeof(CanonicalJsonException));
        var inTask = new FuzzTarget("in-task", static _ => Task.FromException(new FormatException("in the task")), typeof(CanonicalJsonException));
        var none = new FuzzTarget("none", static _ => Task.FromException(new CanonicalJsonException("not declared here")), Declared: null);

        Assert.Equal("property", Assert.Throws<FuzzFindingException>(() => RunEnd.Settle(atCall, RunEnd.Start(atCall, []))).Message);
        Assert.Throws<FormatException>(() => RunEnd.Settle(inTask, RunEnd.Start(inTask, [])));
        Assert.Throws<CanonicalJsonException>(() => RunEnd.Settle(none, RunEnd.Start(none, [])));
    }

    [Fact]
    public void A_task_that_has_not_ended_is_reported_and_not_waited_for()
    {
        var pending = new TaskCompletionSource();
        var target = new FuzzTarget("pending", _ => pending.Task, Declared: null);

        InvalidOperationException reported = Assert.Throws<InvalidOperationException>(() => RunEnd.Settle(target, RunEnd.Start(target, [])));

        Assert.Contains("'pending' did not finish", reported.Message, StringComparison.Ordinal);
        Assert.False(pending.Task.IsCompleted);
    }

    [Fact]
    public void A_cancelled_task_is_not_an_expected_end()
    {
        var target = new FuzzTarget("cancelled", static _ => Task.FromCanceled(new CancellationToken(canceled: true)), typeof(OperationCanceledException));

        Assert.Throws<OperationCanceledException>(() => RunEnd.Settle(target, RunEnd.Start(target, [])));
    }

    [Fact]
    public void Every_committed_seed_has_ended_when_its_target_returns_and_ends_as_expected()
    {
        int seeds = 0;
        foreach (FuzzTarget target in Targets.All)
        {
            foreach (string file in SeedCorpus.FilesOnDisk(target.Name))
            {
                Task run = RunEnd.Start(target, SeedCorpus.Read(target.Name, file));

                Assert.True(run.IsCompleted, $"{target.Name}/{file} had not ended when its target returned");
                RunEnd.Settle(target, run);
                seeds++;
            }
        }

        // Seven targets of 420 seeds each: P5's five and the two of P8.4 contract 3.
        Assert.Equal(2_940, seeds);
    }
}
