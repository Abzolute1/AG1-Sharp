namespace Ag1.Domain.Ports;

/// <summary>
/// The journal's side of the vault (P6.4 contract 5; plan revision 90, C35): a large value's DPAPI ciphertext in the
/// <c>secrets</c> table, and the <c>secret.set</c> and <c>secret.deleted</c> events that say a value changed. Only
/// ciphertext and a fingerprint ever pass through here; each change is one transaction.
/// </summary>
public interface ISecretCipherStore
{
    /// <summary>
    /// Records that <paramref name="kind"/>/<paramref name="name"/> was set, with <paramref name="fingerprint"/>: keeps
    /// <paramref name="ciphertext"/> in its row, or removes the row when the value is kept elsewhere (null).
    /// </summary>
    ValueTask SetAsync(string kind, string name, ReadOnlyMemory<byte>? ciphertext, string fingerprint, CancellationToken cancellationToken);

    /// <summary>The ciphertext kept under <paramref name="kind"/>/<paramref name="name"/>, or null.</summary>
    ValueTask<byte[]?> FindAsync(string kind, string name, CancellationToken cancellationToken);

    /// <summary>Removes the row, if any, and records that the secret was deleted.</summary>
    ValueTask DeletedAsync(string kind, string name, CancellationToken cancellationToken);
}
