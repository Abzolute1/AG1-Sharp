using Calc;
using Xunit;

namespace Calc.Tests;

public sealed class CalculatorTests
{
    [Fact]
    public void Negating_flips_the_sign() => Assert.Equal(-3, Calculator.Negate(3));

    [Fact]
    public void Two_and_two_make_four() => Assert.Equal(4, Calculator.Add(2, 2));
}
