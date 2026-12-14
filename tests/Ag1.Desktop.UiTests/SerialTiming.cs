namespace Ag1.Desktop.UiTests;

/// <summary>
/// Runs every UI test of this assembly one at a time: each drives a whole app on the one interactive desktop, and the
/// cold start is a time measured on the reference machine (contract AC-6.01), not against the other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialTiming
{
    public const string Name = "Desktop";

    /// <summary>The trait of a timing test, so that a run of every test project at once can leave it for a run of its own.</summary>
    public const string Trait = "Measure";

    /// <summary>The value of <see cref="Trait"/>.</summary>
    public const string Budget = "Budget";
}
