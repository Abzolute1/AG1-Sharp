namespace Ag1.Fuzz;

/// <summary>How one seed ended (AC-5.11).</summary>
public enum SeedEnd
{
    /// <summary>The target returned, every property holding.</summary>
    Returned = 0,

    /// <summary>The target threw the one exception it declares.</summary>
    Declared,

    /// <summary>The target threw something else, a <see cref="FuzzFindingException"/> among them: a finding.</summary>
    Undeclared,

    /// <summary>The target did not end within <see cref="SeedRun.Limit"/>: a finding.</summary>
    Hung,
}
