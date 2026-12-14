namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// Which bytes of a stored artifact an <c>artifact read</c> result showed (plan revision 55, E3): such a page is linked
/// to the artifact it came from, never to a new one, and is reduced to the "prior read evicted" stub.
/// </summary>
/// <param name="Offset">The first byte of the page.</param>
/// <param name="Bytes">How many bytes it showed.</param>
/// <param name="Total">How many bytes the artifact holds.</param>
internal sealed record PageRange(long Offset, long Bytes, long Total);
