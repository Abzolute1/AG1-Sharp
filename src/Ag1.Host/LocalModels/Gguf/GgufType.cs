namespace Ag1.Host.LocalModels.Gguf;

/// <summary>The value types of GGUF metadata, numbered as <c>gguf.h</c> numbers them.</summary>
internal enum GgufType : uint
{
    /// <summary>An unsigned byte.</summary>
    UInt8 = 0,

    /// <summary>A signed byte.</summary>
    Int8 = 1,

    /// <summary>An unsigned 16-bit value.</summary>
    UInt16 = 2,

    /// <summary>A signed 16-bit value.</summary>
    Int16 = 3,

    /// <summary>An unsigned 32-bit value.</summary>
    UInt32 = 4,

    /// <summary>A signed 32-bit value.</summary>
    Int32 = 5,

    /// <summary>A 32-bit float.</summary>
    Float32 = 6,

    /// <summary>A byte, 0 or 1.</summary>
    Bool = 7,

    /// <summary>A length-prefixed UTF-8 string.</summary>
    Text = 8,

    /// <summary>An array: its element type, its length, then its elements.</summary>
    Array = 9,

    /// <summary>An unsigned 64-bit value.</summary>
    UInt64 = 10,

    /// <summary>A signed 64-bit value.</summary>
    Int64 = 11,

    /// <summary>A 64-bit float.</summary>
    Float64 = 12,
}
