using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// An encoding the text tools read and write back unchanged (audit T7): UTF-8 with or without a byte order mark, and
/// UTF-16 in either byte order behind its byte order mark. Each decodes strictly, so text that decodes encodes again
/// to exactly the same bytes. Nothing else is guessed: content in a legacy code page is not one of these, and no tool
/// converts it as a side effect. All four are built into .NET, so they work alike under Native AOT.
/// </summary>
public sealed class TextEncoding
{
    private TextEncoding(string name, Encoding strict, byte[] preamble)
    {
        Name = name;
        Strict = strict;
        Preamble = preamble;
    }

    /// <summary>UTF-8 without a byte order mark, the default for new files.</summary>
    public static TextEncoding Utf8 { get; } = new("utf-8", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), []);

    /// <summary>UTF-8 behind the byte order mark EF BB BF.</summary>
    public static TextEncoding Utf8Bom { get; } = new("utf-8 with BOM", Utf8.Strict, [0xEF, 0xBB, 0xBF]);

    /// <summary>UTF-16 little-endian behind the byte order mark FF FE, as Windows PowerShell 5.1 writes it.</summary>
    public static TextEncoding Utf16LittleEndian { get; } = new("utf-16le with BOM", new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true), [0xFF, 0xFE]);

    /// <summary>UTF-16 big-endian behind the byte order mark FE FF.</summary>
    public static TextEncoding Utf16BigEndian { get; } = new("utf-16be with BOM", new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true), [0xFE, 0xFF]);

    /// <summary>How the tools name it to the model, for example <c>utf-16le with BOM</c>.</summary>
    public string Name { get; }

    /// <summary>The byte order mark it starts with; empty for plain UTF-8.</summary>
    public IReadOnlyList<byte> Preamble { get; }

    /// <summary>Whether it is UTF-16, whose text has a NUL byte in nearly every character.</summary>
    public bool IsUtf16 => Preamble.Count == 2;

    /// <summary>The decoder and encoder that refuse what is not well-formed.</summary>
    internal Encoding Strict { get; }

    /// <summary>The encoding <paramref name="content"/> declares by its byte order mark; plain UTF-8 when it has none.</summary>
    public static TextEncoding Detect(ReadOnlySpan<byte> content) =>
        content.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? Utf8Bom
        : content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Utf16LittleEndian
        : content.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Utf16BigEndian
        : Utf8;

    /// <summary>The encoding of the text after the byte order mark that puts U+FFFD for what is not well-formed, for display.</summary>
    public Encoding Display => IsUtf16 ? (Preamble[0] == 0xFE ? Encoding.BigEndianUnicode : Encoding.Unicode) : Encoding.UTF8;

    /// <inheritdoc />
    public override string ToString() => Name;
}
