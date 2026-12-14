namespace Ag1.Host.Mcp;

/// <summary>How a listed tool stands (plan revision 111, design notes C10).</summary>
internal enum McpToolState
{
    /// <summary>No approval was ever recorded for it, or its server was registered again since.</summary>
    Unapproved,

    /// <summary>Approved under the digest it is listed with.</summary>
    Approved,

    /// <summary>Approved once under other metadata; it must be approved again.</summary>
    Drifted,

    /// <summary>Its name or size is beyond what AG1 Sharp takes (audit 2026-12-02, item 6): never approved, never called.</summary>
    Refused,
}
