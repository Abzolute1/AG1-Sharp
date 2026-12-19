namespace Ag1.Contracts.Ipc;

// The vault's methods (design spec §7.5, P6.4 contract 5; plan revision 90, design notes C35). Only
// secret.set carries a value, from the owner to the Host; nothing the Host sends back ever does.

/// <summary>
/// <c>secret.set</c>: owner only, and asked in the approval dialog (SI-11). The value is UTF-8, base64 on the wire, cleared
/// by the Host once it is stored or refused.
/// </summary>
/// <param name="Kind">The secret's kind, for example <c>provider</c>.</param>
/// <param name="Name">Its name within the kind, for example <c>anthropic</c>.</param>
/// <param name="ValueBase64">The value's UTF-8 bytes; base64 on the wire, as <c>valueBase64</c>.</param>
public sealed record SecretSetBody(string Kind, string Name, ReadOnlyMemory<byte> ValueBase64)
{
    /// <summary>For a pasted GitHub sign-in, check the candidate with GitHub before replacing the installed credential.</summary>
    public bool? CheckGitHub { get; init; }

    /// <summary>A fresh manual MCP setup reference. Reconcile with saved registrations after a restart.</summary>
    public bool? ForMcpRegistration { get; init; }

    /// <summary>Names the secret and nothing of its value.</summary>
    public override string ToString() => $"secret.set {Kind}/{Name}";
}

/// <summary><c>secret.status</c> (open to <c>automation</c>) and <c>secret.delete</c> (owner only, asked): which secret.</summary>
/// <param name="Kind">The secret's kind.</param>
/// <param name="Name">Its name within the kind.</param>
public sealed record SecretRefBody(string Kind, string Name);

/// <summary>The answer of <c>secret.set</c>, <c>secret.status</c> and <c>secret.delete</c>: whether a value is stored, and its fingerprint.</summary>
/// <param name="Kind">The secret's kind.</param>
/// <param name="Name">Its name within the kind.</param>
/// <param name="Present">Whether a value is stored.</param>
/// <param name="Fingerprint8">The first 8 hex characters of an HMAC of the value under the install's key; absent when no value is stored.</param>
public sealed record SecretStatusBody(string Kind, string Name, bool Present, string? Fingerprint8 = null);
