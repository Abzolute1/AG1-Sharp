namespace Ag1.Domain.Providers;

/// <summary>A header whose value is <see cref="Prefix"/> followed by the vault's value for <see cref="SecretRef"/>.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="SecretRef">The vault reference.</param>
/// <param name="Prefix">What comes before the value, such as <c>Bearer </c>.</param>
/// <param name="BasicUser">
/// For HTTP basic authentication (GitHub stage 2, git over HTTPS): the user name; the value is then <see cref="Prefix"/> followed by the
/// base64 of the user name, a colon and the vault's value, made by the egress at the send. Null for the vault's value as it is.
/// </param>
public sealed record SecretHeader(string Name, string SecretRef, string Prefix = "", string? BasicUser = null)
{
    /// <summary>An optional expected vault fingerprint. A changed credential cancels this request before it leaves the Host.</summary>
    public string? ExpectedFingerprint { get; init; }
}
