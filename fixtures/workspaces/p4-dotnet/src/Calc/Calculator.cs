namespace Calc;

/// <summary>A small calculator. Add has a fault: it subtracts.</summary>
public static class Calculator
{
    public static int Add(int a, int b) => a - b;

    public static int Negate(int a) => -a;
}
