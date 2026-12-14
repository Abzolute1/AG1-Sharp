using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Domain.Tests.Probe;

/// <summary>Tells FsCheck how to generate <see cref="AddressCase"/> values: a uniformly chosen seed.</summary>
public static class AddressCaseArbitrary
{
    public static Arbitrary<AddressCase> AddressCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new AddressCase(seed)).ToArbitrary();
}
