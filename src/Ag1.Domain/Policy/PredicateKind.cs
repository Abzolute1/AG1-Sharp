namespace Ag1.Domain.Policy;

/// <summary>How a user rule compares an argument with its value.</summary>
public enum PredicateKind
{
    /// <summary>Never a comparison; the value of an unset field.</summary>
    None = 0,

    /// <summary>The argument is exactly the value.</summary>
    Equal,

    /// <summary>The argument begins with the value.</summary>
    Prefix,
}
