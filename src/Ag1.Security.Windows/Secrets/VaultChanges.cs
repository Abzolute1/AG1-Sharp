using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Security.Windows.Secrets;

/// <summary>
/// Moves the Credential Manager side of a vault change across the journal commit. Only one change can be in flight,
/// under the vault gate. A private temporary credential is named by the exact event id, never by a caller-supplied
/// name. It holds a proposed small value or a one-byte marker for an encrypted value or a deletion.
/// </summary>
internal sealed class VaultChanges(ISecretCipherStore journal, string prefix, Func<byte[], string> fingerprint)
{
    private readonly string _pending = prefix + "/@pending/";
    private bool _checked;

    /// <summary>Writes only after recovery and any conditional check. Until the journal commits the active value is untouched.</summary>
    public async ValueTask CommitAsync(string kind, string name, string? next, byte[]? small, byte[]? cipher, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var change = new SecretChange(journal.NewChangeId(), kind, name, next);
        string stage = _pending + change.Id;
        _checked = false;
        CredentialStore.Write(stage, small ?? [0]);
        try
        {
            ReadOnlyMemory<byte>? row = cipher is null ? (ReadOnlyMemory<byte>?)null : cipher.AsMemory();
            await journal.CommitAsync(change, row, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A failed reply can precede or follow a successful commit. Reconcile against the durable event.
            // If either store is unavailable the temporary credential remains for the next attempt.
            await RecoverAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        Apply(change, small);
        CredentialStore.Delete(stage);
        _checked = true;
    }

    /// <summary>
    /// Before the first use, or after an interrupted change, finish exactly the latest commit and discard uncommitted
    /// proposals. Both replacing the active credential and retiring it are idempotent. No operation appends a second event.
    /// </summary>
    public async ValueTask RecoverAsync(CancellationToken cancellationToken)
    {
        if (_checked)
        {
            return;
        }

        IReadOnlyList<string> staged = CredentialStore.List(_pending + "*");
        if (staged.Count > 0)
        {
            SecretChange? latest = await journal.LastChangeAsync(cancellationToken).ConfigureAwait(false);
            foreach (string stage in staged)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!stage.StartsWith(_pending, StringComparison.Ordinal) || !EventId.TryParse(stage[_pending.Length..], out EventId id))
                {
                    continue;
                }

                if (latest is not null && latest.Id == id)
                {
                    WindowsVault.Check(latest.Kind, latest.Name);
                    if (latest.Fingerprint is null || await journal.FindAsync(latest.Kind, latest.Name, cancellationToken).ConfigureAwait(false) is not null)
                    {
                        Apply(latest, null);
                    }
                    else
                    {
                        PublishSmall(stage, latest);
                    }
                }

                CredentialStore.Delete(stage);
            }
        }

        _checked = true;
    }

    private void PublishSmall(string stage, SecretChange change)
    {
        byte[] value = CredentialStore.Read(stage) ?? throw Unavailable();
        try
        {
            if (value.Length < Redactor.MinTold || !string.Equals(change.Fingerprint, fingerprint(value), StringComparison.Ordinal))
            {
                throw Unavailable();
            }

            Apply(change, value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(value);
        }
    }

    private void Apply(SecretChange change, byte[]? value)
    {
        string target = $"{prefix}/{change.Kind}/{change.Name}";
        if (value is null)
        {
            CredentialStore.Delete(target);
        }
        else
        {
            CredentialStore.Write(target, value);
        }
    }

    private static Ag1Exception Unavailable() =>
        new(ErrorCodes.VaultFailed, "A saved credential change could not be verified. Its recovery record has been kept.");
}
