namespace Ag1.Domain.Mcp;

/// <summary>One tool the model can call, as its server lists it now (plan revision 112, design notes C11).</summary>
/// <param name="Name">Its name.</param>
/// <param name="Description">The server's own words for it, untrusted, or null for none.</param>
/// <param name="InputSchema">Its input schema, as JSON text.</param>
/// <param name="Permission"><c>ask</c> or <c>allow</c>.</param>
/// <param name="Effect"><c>read</c>, <c>write</c>, <c>unknown</c> or <c>consequential</c>.</param>
public sealed record McpCallableTool(string Name, string? Description, string InputSchema, string Permission, string Effect);
