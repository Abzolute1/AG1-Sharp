using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>Tells FsCheck how to generate <see cref="SessionCase"/> values: a uniformly chosen seed.</summary>
public static class SessionCaseArbitrary
{
    public static Arbitrary<SessionCase> SessionCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new SessionCase(seed)).ToArbitrary();
}
