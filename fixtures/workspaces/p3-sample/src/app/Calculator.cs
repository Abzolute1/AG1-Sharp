using System;
using System.Globalization;

namespace Tally.App;

/// <summary>Evaluates expressions of the form "left operator right".</summary>
public sealed class Calculator
{
    public decimal Evaluate(string expression)
    {
        string[] parts = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        {
            throw new FormatException("expected: <number> <operator> <number>");
        }

        decimal left = decimal.Parse(parts[0], CultureInfo.InvariantCulture);
        decimal right = decimal.Parse(parts[2], CultureInfo.InvariantCulture);
        return parts[1] switch
        {
            "+" => Add(left, right),
            "-" => Subtract(left, right),
            "*" => Multiply(left, right),
            "/" => Divide(left, right),
            _ => throw new FormatException("unknown operator: " + parts[1]),
        };
    }

    public static decimal Add(decimal left, decimal right) => left + right;

    public static decimal Subtract(decimal left, decimal right) => left - right;

    public static decimal Multiply(decimal left, decimal right) => left * right;

    public static decimal Divide(decimal left, decimal right)
    {
        if (right == 0)
        {
            throw new DivideByZeroException();
        }

        return left / right;
    }
}
