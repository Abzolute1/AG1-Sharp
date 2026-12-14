namespace Ag1.Tools.Arguments;

/// <summary>
/// The arguments of <c>source_context</c> (P4.4 contract 7; plan revision 38, S5): the excerpts of a capsule and its
/// size in characters.
/// </summary>
/// <param name="Excerpts">At most 8 excerpts, in the order they are filled.</param>
/// <param name="MaxChars">The capsule's size; 12,000 when absent, clamped to 4,000 to 24,000.</param>
public sealed record SourceContextArguments(IReadOnlyList<ExcerptRequest> Excerpts, int? MaxChars = null);
