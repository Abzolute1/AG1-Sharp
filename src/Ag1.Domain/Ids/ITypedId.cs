namespace Ag1.Domain.Ids;

/// <summary>
/// The shape shared by the sixteen identifier types, so that parsing, formatting and serialisation are written once.
/// </summary>
/// <typeparam name="TSelf">The identifier type itself.</typeparam>
public interface ITypedId<TSelf>
    where TSelf : struct, ITypedId<TSelf>
{
    /// <summary>The three-letter prefix that precedes the underscore.</summary>
    static abstract string Prefix { get; }

    /// <summary>The 128-bit value rendered as the 32 hex digits.</summary>
    UInt128 Value { get; }

    /// <summary>Wraps a 128-bit value.</summary>
    static abstract TSelf FromValue(UInt128 value);
}
