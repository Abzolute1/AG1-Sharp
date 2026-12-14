namespace Ag1.Gate;

/// <summary>One step of a phase gate. A step passes or fails; there is no "skipped" and no placeholder pass.</summary>
internal abstract class GateStep
{
    /// <summary>The step id, for example <c>G2</c>.</summary>
    public abstract string Id { get; }

    /// <summary>A short name, for example <c>build</c>.</summary>
    public abstract string Title { get; }

    /// <summary>Whether the step runs only with <c>--release</c> (mutation testing, timed fuzzing, live smoke).</summary>
    public virtual bool ReleaseOnly => false;

    /// <summary>Runs the step and returns its verdict.</summary>
    public abstract Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken);
}
