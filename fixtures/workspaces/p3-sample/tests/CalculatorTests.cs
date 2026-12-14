using Tally.App;
using Xunit;

namespace Tally.Tests;

public sealed class CalculatorTests
{
    [Theory]
    [InlineData("2 + 3", 5)]
    [InlineData("7 - 10", -3)]
    [InlineData("6 * 7", 42)]
    [InlineData("10 / 4", 2.5)]
    public void Evaluate_returns_the_result(string expression, double expected)
    {
        var calculator = new Calculator();

        Assert.Equal((decimal)expected, calculator.Evaluate(expression));
    }

    [Fact]
    public void Divide_by_zero_throws()
    {
        Assert.Throws<System.DivideByZeroException>(() => Calculator.Divide(1, 0));
    }
}
