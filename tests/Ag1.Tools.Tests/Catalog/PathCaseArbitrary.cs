using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>Tells FsCheck how to generate <see cref="PathCase"/> values: a uniformly chosen seed.</summary>
public static class PathCaseArbitrary
{
    public static Arbitrary<PathCase> PathCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => Catalog.PathCase.From(seed)).ToArbitrary();
}
