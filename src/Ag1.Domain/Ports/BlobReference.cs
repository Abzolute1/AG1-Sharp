using System.Runtime.InteropServices;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>Names a stored blob by its content.</summary>
/// <param name="Digest">The SHA-256 of the content.</param>
/// <param name="Size">The content length in bytes.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct BlobReference(Sha256Digest Digest, long Size);
