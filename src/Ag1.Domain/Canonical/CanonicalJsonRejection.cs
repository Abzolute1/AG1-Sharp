namespace Ag1.Domain.Canonical;

/// <summary>Why an input is not acceptable to AG1-CJ1 (design spec §7.11, rules 1, 2 and 5).</summary>
public enum CanonicalJsonRejection
{
    /// <summary>The input was accepted.</summary>
    None = 0,

    /// <summary>The input is longer than 1 MiB.</summary>
    TooLarge,

    /// <summary>The input starts with a UTF-8 byte-order mark.</summary>
    ByteOrderMark,

    /// <summary>The input is not well-formed UTF-8.</summary>
    InvalidUtf8,

    /// <summary>The input is not one RFC 8259 JSON value.</summary>
    InvalidJson,

    /// <summary>Arrays and objects are nested more than 64 deep.</summary>
    TooDeep,

    /// <summary>An object has two members with the same name.</summary>
    DuplicateMember,

    /// <summary>A string contains a UTF-16 surrogate escape that is not half of a valid pair.</summary>
    UnpairedSurrogate,
}
