namespace Ag1.Security.Windows.Tests.Perf;

/// <summary>
/// Runs the timing tests of design spec §10.6 on their own, after the parallel test classes of this assembly have
/// finished: a budget is measured on the reference machine, not against the other tests of the same run.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialTiming
{
    public const string Name = "Perf";

    /// <summary>The trait of a §10.6 budget test, so that a run of every test project at once can leave it for a run of its own.</summary>
    public const string Trait = "Measure";

    /// <summary>The value of <see cref="Trait"/>.</summary>
    public const string Budget = "Budget";
}
