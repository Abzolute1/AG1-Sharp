using Ag1.Gate;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>A gate step with a scripted verdict that records whether it ran.</summary>
internal sealed class FakeStep : GateStep
{
    private readonly Func<StepVerdict> _verdict;

    public FakeStep(string id, Func<StepVerdict> verdict, bool releaseOnly = false)
    {
        Id = id;
        _verdict = verdict;
        ReleaseOnly = releaseOnly;
    }

    public override string Id { get; }

    public override string Title => "fake " + Id;

    public override bool ReleaseOnly { get; }

    public bool Ran { get; private set; }

    public static FakeStep Passing(string id, bool releaseOnly = false) => new(id, static () => StepVerdict.Pass("ok"), releaseOnly);

    public static FakeStep Failing(string id) => new(id, static () => StepVerdict.Fail("broken"));

    public override Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        Ran = true;
        return Task.FromResult(_verdict());
    }
}
