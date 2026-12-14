namespace Ag1.Testing.Journals;

/// <summary>One generated journal workload, identified by the seed that reproduces it.</summary>
/// <param name="Seed">The seed of the random sequence.</param>
public sealed record WorkloadCase(int Seed)
{
    /// <summary>How many steps the workload runs: between 30 and 69.</summary>
    public int Steps => 30 + (Seed % 40);
}
