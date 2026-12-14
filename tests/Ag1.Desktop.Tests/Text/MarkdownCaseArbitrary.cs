using FsCheck;
using FsCheck.Fluent;

namespace Ag1.Desktop.Tests.Text;

/// <summary>Tells FsCheck how to generate <see cref="MarkdownCase"/> values: a uniformly chosen seed.</summary>
public static class MarkdownCaseArbitrary
{
    public static Arbitrary<MarkdownCase> MarkdownCase() =>
        Gen.Choose(0, int.MaxValue).Select(static seed => new MarkdownCase(seed)).ToArbitrary();
}
