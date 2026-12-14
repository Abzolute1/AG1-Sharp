using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tools;

/// <summary>
/// A shell interpreter as it was resolved and pinned when a turn was admitted (design spec P3.4 contract 8,
/// revision 19, S-P3-12): opened as §7.8 step 1 opens an executable, with its identity and size read from the
/// pinned handle. The tool host runs it only while the file it opens has all four values.
/// </summary>
/// <param name="Shell">The name the <c>shell</c> tool knows it by, for example <c>powershell</c>.</param>
/// <param name="Path">The final path of the executable.</param>
/// <param name="Sha256">The digest of the executable's bytes.</param>
/// <param name="VolumeSerial">The serial number of the executable's volume.</param>
/// <param name="FileId">The executable's 128-bit file id, as 32 lower-case hex digits.</param>
/// <param name="Size">The executable's size in bytes, equal to the bytes hashed.</param>
public sealed record InterpreterIdentity(string Shell, string Path, Sha256Digest Sha256, ulong VolumeSerial, string FileId, long Size);
