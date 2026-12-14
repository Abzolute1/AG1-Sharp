using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>Tells FsCheck how to generate <see cref="DraftCase"/> values: a uniformly chosen seed.</summary>
public static class DraftCaseArbitrary
{
    public static Arbitrary<DraftCase> DraftCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new DraftCase(seed)).ToArbitrary();
}
