namespace Ag1.Tools.Data;

/// <summary>What <c>source_context</c> answers (P4.4 contract 7): each excerpt, and the characters of text it holds.</summary>
/// <param name="Excerpts">The excerpts, in the order asked.</param>
/// <param name="Chars">The UTF-16 units of excerpt text in all.</param>
public sealed record SourceContextData(IReadOnlyList<Excerpt> Excerpts, int Chars);
