namespace Ag1.Domain.Policy;

/// <summary>One condition of a user rule: a named top-level scalar argument compared with a value, ordinally.</summary>
/// <param name="Argument">The argument's name.</param>
/// <param name="Kind">Equality or prefix.</param>
/// <param name="Value">The value to compare with.</param>
public sealed record ArgumentPredicate(string Argument, PredicateKind Kind, string Value)
{
    /// <summary>Whether <paramref name="arguments"/> has the argument and it satisfies the comparison.</summary>
    public bool IsSatisfiedBy(IReadOnlyDictionary<string, string> arguments) =>
        arguments.TryGetValue(Argument, out string? actual) && Kind switch
        {
            PredicateKind.Equal => string.Equals(actual, Value, StringComparison.Ordinal),
            PredicateKind.Prefix => actual.StartsWith(Value, StringComparison.Ordinal),
            _ => false,
        };
}
