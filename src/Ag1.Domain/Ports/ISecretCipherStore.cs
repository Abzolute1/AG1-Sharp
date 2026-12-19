using Ag1.Domain.Ids;
using Ag1.Domain.Secrets;

namespace Ag1.Domain.Ports;

/// <summary>
/// The journal's side of the vault. A change of the large-value ciphertext and the event that identifies
/// the change commit together. A small value is kept only in Credential Manager.
/// </summary>
public interface ISecretCipherStore
{
    /// <summary>Reserves the event id of a change, allowing the vault to stage a value against it before committing.</summary>
    EventId NewChangeId();

    /// <summary>Commits a set or delete under its reserved event id. A null ciphertext removes any encrypted row.</summary>
    ValueTask CommitAsync(SecretChange change, ReadOnlyMemory<byte>? ciphertext, CancellationToken cancellationToken);

    /// <summary>The most recent committed vault event, or null before the first. Changes are serialized by the vault.</summary>
    ValueTask<SecretChange?> LastChangeAsync(CancellationToken cancellationToken);

    /// <summary>The ciphertext kept under <paramref name="kind"/>/<paramref name="name"/>, or null.</summary>
    ValueTask<byte[]?> FindAsync(string kind, string name, CancellationToken cancellationToken);

    /// <summary>Records a set and keeps the ciphertext if the value is stored in the journal.</summary>
    ValueTask SetAsync(string kind, string name, ReadOnlyMemory<byte>? ciphertext, string fingerprint, CancellationToken cancellationToken) =>
        CommitAsync(new SecretChange(NewChangeId(), kind, name, fingerprint), ciphertext, cancellationToken);

    /// <summary>Removes the row, if any, and records that the secret was deleted.</summary>
    ValueTask DeletedAsync(string kind, string name, CancellationToken cancellationToken) =>
        CommitAsync(new SecretChange(NewChangeId(), kind, name, null), null, cancellationToken);
}
