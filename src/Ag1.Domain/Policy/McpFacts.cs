namespace Ag1.Domain.Policy;

/// <summary>
/// What a decision reads of an MCP tool's grant (plan revision 112, design notes C11): two flags, never the
/// server's or the tool's text.
/// </summary>
/// <param name="AlwaysAsks">The permission is <c>ask</c>, or the effect <c>unknown</c> or <c>consequential</c> (F-8).</param>
/// <param name="ReadEffect">The effect is <c>read</c>; nothing else runs while a goal is planned (F-3).</param>
public sealed record McpFacts(bool AlwaysAsks, bool ReadEffect);
