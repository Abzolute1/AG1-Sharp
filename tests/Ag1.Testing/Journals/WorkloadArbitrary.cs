using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Testing.Journals;

/// <summary>The FsCheck generator for journal workloads (design spec §10.4): a uniformly chosen seed.</summary>
public static class WorkloadArbitrary
{
    /// <summary>Generates <see cref="Journals.WorkloadCase"/> values.</summary>
    public static Arbitrary<WorkloadCase> WorkloadCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new WorkloadCase(seed)).ToArbitrary();
}
