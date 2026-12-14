namespace App.Tests;

public sealed class CalcTests
{
    [Fact]
    public void Two_and_two_make_four() => Assert.Equal(4, Calc.Add(2, 2));

    [Fact]
    public void Zero_is_neutral() => Assert.Equal(3, Calc.Add(3, 0));
}
