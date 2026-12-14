namespace Ag1.Domain.Mcp;

/// <summary>
/// The words of a tool's trust as the journal stores them (P7.4 contract 4; plan revision 109, design notes C8): its
/// permission, <c>ask</c> by default, <c>allow</c> or <c>deny</c>; its effect, <c>unknown</c> by default, <c>read</c>,
/// <c>write</c> or <c>consequential</c>.
/// </summary>
public static class McpTrustWords
{
    public const string Ask = "ask";
    public const string Allow = "allow";
    public const string Deny = "deny";

    public const string Read = "read";
    public const string Write = "write";
    public const string Unknown = "unknown";
    public const string Consequential = "consequential";

    /// <summary>Whether <paramref name="permission"/> is one of the three permissions.</summary>
    public static bool IsPermission(string? permission) => permission is Ask or Allow or Deny;

    /// <summary>Whether <paramref name="effect"/> is one of the four effects.</summary>
    public static bool IsEffect(string? effect) => effect is Read or Write or Unknown or Consequential;
}
