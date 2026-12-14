namespace Ag1.Tools.Data;

/// <summary>What <c>read</c> found. <c>Sha256</c> is the digest of the whole file as 64 hex digits; <c>Text</c> holds the lines behind their numbers.</summary>
/// <param name="Path">The file, relative to the workspace root.</param>
/// <param name="Sha256">The digest of the whole file.</param>
/// <param name="Bytes">The size of the file.</param>
/// <param name="FirstLine">The number of the first line returned; 0 when none is.</param>
/// <param name="LineCount">How many lines are returned.</param>
/// <param name="TotalLines">How many lines the file has.</param>
/// <param name="Truncated">Whether lines were left out or cut.</param>
/// <param name="NextOffset">The offset to continue with, when more lines follow.</param>
/// <param name="Text">The lines behind their numbers.</param>
/// <param name="Encoding">
/// The file's encoding (audit T7): <see cref="Ag1.Tools.Text.TextEncoding.Name"/>, or <see cref="NotUtf8"/>; null in a receipt from
/// before encodings were named.
/// </param>
public sealed record ReadData(string Path, string Sha256, long Bytes, int FirstLine, int LineCount, int TotalLines, bool Truncated, int? NextOffset, string Text, string? Encoding = null)
{
    /// <summary>The encoding of a file without a byte order mark that is not well-formed UTF-8.</summary>
    public const string NotUtf8 = "not UTF-8";
}
