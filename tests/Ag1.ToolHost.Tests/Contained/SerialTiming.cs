namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Runs the timing measurements of this assembly on their own, after its parallel test classes have finished: a time
/// is measured on the reference machine, not against the other tests of the same run.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialTiming
{
    public const string Name = "Perf";

    /// <summary>The trait of a timing test, so that a run of every test project at once can leave it for a run of its own.</summary>
    public const string Trait = "Measure";

    /// <summary>The value of <see cref="Trait"/>.</summary>
    public const string Budget = "Budget";
}
