namespace Ag1.Tools.Data;

/// <summary>
/// What <c>write</c> did, or in a preview would do. The diff is an output stream; the digests before and after are the
/// receipt's target. A file that was text keeps its encoding and, when they were all alike, its line endings (audit T7).
/// </summary>
/// <param name="Preview">Whether nothing was written: the call was a preview.</param>
/// <param name="Created">Whether the file did not exist before.</param>
/// <param name="Bytes">The size of the file as written.</param>
/// <param name="Encoding">The encoding written, for example <c>utf-16le with BOM</c>; null for UTF-8 without a byte order mark.</param>
/// <param name="WindowsLineEndings">Whether every line ending was written as a carriage return and a line feed, as the file had them.</param>
/// <param name="Reencoded">Whether the file was not text in a kept encoding (a legacy code page) and is now UTF-8.</param>
public sealed record WriteData(bool Preview, bool Created, long Bytes, string? Encoding = null, bool WindowsLineEndings = false, bool Reencoded = false);
