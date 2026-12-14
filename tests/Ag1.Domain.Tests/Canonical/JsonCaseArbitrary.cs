using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Domain.Tests.Canonical;

/// <summary>Tells FsCheck how to generate <see cref="JsonCase"/> values: a uniformly chosen seed.</summary>
public static class JsonCaseArbitrary
{
    public static Arbitrary<JsonCase> JsonCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new JsonCase(seed)).ToArbitrary();
}
