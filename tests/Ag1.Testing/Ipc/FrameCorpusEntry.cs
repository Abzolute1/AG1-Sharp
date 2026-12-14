using System.Globalization;

namespace Ag1.Testing.Ipc;

/// <summary>One file of the IPC frame corpus.</summary>
/// <param name="Number">Its position in the corpus, starting at 1.</param>
/// <param name="Valid">Whether the bytes are exactly one well-formed frame carrying a well-formed envelope.</param>
/// <param name="Name">A short description.</param>
/// <param name="Bytes">The bytes of the file once its hex text is decoded.</param>
public sealed record FrameCorpusEntry(int Number, bool Valid, string Name, ReadOnlyMemory<byte> Bytes)
{
    /// <summary>The fixture file name: <c>valid-NNN-name.hex</c> or <c>bad-NNN-name.hex</c>.</summary>
    public string FileName =>
        string.Create(CultureInfo.InvariantCulture, $"{(Valid ? "valid" : "bad")}-{Number:D3}-{Name}.hex");

    /// <inheritdoc />
    public override string ToString() => FileName;
}
