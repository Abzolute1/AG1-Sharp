namespace Ag1.Domain.Secrets;

/// <summary>Whether the vault holds a value, and its fingerprint when it does (P6.4 contract 5; plan revision 90, C35). Never the value.</summary>
/// <param name="Present">Whether a value is stored.</param>
/// <param name="Fingerprint">The first 8 hex characters of an HMAC of the value under the install's key, when present.</param>
public sealed record SecretStatus(bool Present, string? Fingerprint)
{
    /// <summary>No value is stored.</summary>
    public static SecretStatus Absent { get; } = new(false, null);
}
