using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Security.Windows.Secrets;

/// <summary>
/// The Host's vault (P6.4 contract 5; plan revision 90, design notes C35). A value of up to
/// <see cref="CredentialStore.MaxBlob"/> bytes of UTF-8 is a generic credential of the Windows Credential Manager,
/// <c>AG1Sharp/&lt;install&gt;/&lt;kind&gt;/&lt;name&gt;</c>, kept on this machine; the install is 8 hex characters of
/// the data directory's hash, so that two installs, and a test's Host, never share a credential. A larger value is DPAPI ciphertext in the journal's
/// <c>secrets</c> table, under entropy fixed in code. Either way the journal records that the value changed, with its
/// fingerprint, and never the value. Every value is told to the redactor before it is handed out or once it is stored.
/// </summary>
public sealed class WindowsVault : ISecretVault, IConditionalSecretStore, IDisposable
{
    /// <summary>The first part of every credential's target.</summary>
    public const string ProductPrefix = "AG1Sharp";

    private const string KeyKind = "install";
    private const string KeyName = "fingerprint-key";
    private const int KeyBytes = 32;

    private static readonly byte[] ProductEntropy = "AG1 Sharp vault, journal ciphertext, version 1"u8.ToArray();

    private readonly ISecretCipherStore _journal;
    private readonly Redactor _redactor;
    private readonly string _prefix;
    private readonly byte[] _entropy;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private byte[]? _key;

    /// <summary>Creates a vault under another prefix and entropy, as the DPAPI tests do.</summary>
    internal WindowsVault(ISecretCipherStore journal, Redactor redactor, string prefix, byte[] entropy)
    {
        _journal = journal;
        _redactor = redactor;
        _prefix = prefix;
        _entropy = entropy;
    }

    /// <summary>The prefix of every credential this vault keeps.</summary>
    internal string Prefix => _prefix;

    /// <summary>The vault of the install whose data directory is <paramref name="dataDirectory"/>.</summary>
    /// <param name="journal">That install's journal, where large values and the record of changes are kept.</param>
    /// <param name="redactor">The redactor every value is told to.</param>
    /// <param name="dataDirectory">The install's data directory.</param>
    public static WindowsVault ForInstall(ISecretCipherStore journal, Redactor redactor, string dataDirectory) =>
        new(journal, redactor, PrefixOf(dataDirectory), ProductEntropy);

    /// <summary>The prefix of the credentials of the install whose data directory is <paramref name="dataDirectory"/>.</summary>
    internal static string PrefixOf(string dataDirectory)
    {
        string install = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        return $"{ProductPrefix}/{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(install)).AsSpan(0, 4))}";
    }

    /// <summary>
    /// The target names of every credential this install keeps, its own key among them (plan revision 124, H3: an uninstall
    /// with <c>--purge</c> shows them by name before it removes them).
    /// </summary>
    public IReadOnlyList<string> Entries() => CredentialStore.List($"{_prefix}/*");

    /// <summary>Removes every credential of this install, its own key too, for an uninstall with <c>--purge</c> (plan revision 124, H3).</summary>
    /// <returns>How many were removed.</returns>
    public int Purge() => Forget(_prefix);

    /// <summary>
    /// Removes every credential under <paramref name="prefix"/>, the install key too, as a test's cleanup does once its
    /// Host has stopped, and as <see cref="Purge"/> does for an uninstall.
    /// </summary>
    /// <returns>How many were removed.</returns>
    internal static int Forget(string prefix)
    {
        IReadOnlyList<string> targets = CredentialStore.List($"{prefix}/*");
        foreach (string target in targets)
        {
            CredentialStore.Delete(target);
        }

        return targets.Count;
    }

    /// <inheritdoc />
    public async ValueTask<SecretValue?> TryGetAsync(string secretRef, CancellationToken cancellationToken)
    {
        if (SecretNames.Refusal(SecretNames.ProviderKind, secretRef) is not null)
        {
            return null;
        }

        byte[]? bytes;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bytes = await ReadLockedAsync(SecretNames.ProviderKind, secretRef, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (bytes is null)
        {
            return null;
        }

        try
        {
            SecretValue value = Decode(bytes);
            _redactor.Tell(value);
            return value;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken)
    {
        byte[] bytes = Checked(kind, name, value);
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return Fingerprint(KeyLocked(), bytes);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <inheritdoc />
    public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) =>
        SetCoreAsync(kind, name, value, null, cancellationToken);

    /// <inheritdoc />
    public ValueTask<SecretStatus> SetIfUnchangedAsync(string kind, string name, SecretValue value, SecretStatus expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return SetCoreAsync(kind, name, value, expected, cancellationToken);
    }

    private async ValueTask<SecretStatus> SetCoreAsync(string kind, string name, SecretValue value, SecretStatus? expected, CancellationToken cancellationToken)
    {
        byte[] bytes = Checked(kind, name, value);
        try
        {
            _redactor.Tell(value);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await CheckCurrentAsync(kind, name, expected, cancellationToken).ConfigureAwait(false);
                string fingerprint = Fingerprint(KeyLocked(), bytes);
                string target = Target(kind, name);
                if (bytes.Length <= CredentialStore.MaxBlob)
                {
                    await StoreCredentialAsync(kind, name, target, bytes, fingerprint, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    // Readers prefer Credential Manager. Until the encrypted replacement is
                    // durable a failed journal operation must leave the previous key usable.
                    byte[] cipher = Dpapi.Protect(bytes, _entropy);
                    await _journal.SetAsync(kind, name, cipher, fingerprint, cancellationToken).ConfigureAwait(false);
                    CredentialStore.Delete(target);
                }

                return new SecretStatus(true, fingerprint);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private async ValueTask StoreCredentialAsync(string kind, string name, string target, byte[] bytes, string fingerprint, CancellationToken cancellationToken)
    {
        byte[]? previous = CredentialStore.Read(target);
        try
        {
            bool hadCipher = previous is null && await _journal.FindAsync(kind, name, cancellationToken).ConfigureAwait(false) is not null;
            CredentialStore.Write(target, bytes);
            try
            {
                await _journal.SetAsync(kind, name, ciphertext: null, fingerprint, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (previous is not null)
                {
                    CredentialStore.Write(target, previous);
                }
                else if (!hadCipher || await _journal.FindAsync(kind, name, CancellationToken.None).ConfigureAwait(false) is not null)
                {
                    // If the old encrypted row has already gone, the commit took effect
                    // even if its reply was lost. Preserve the only remaining copy.
                    CredentialStore.Delete(target);
                }

                throw;
            }
        }
        finally
        {
            if (previous is not null)
            {
                CryptographicOperations.ZeroMemory(previous);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken)
    {
        Check(kind, name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StatusLockedAsync(kind, name, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<SecretStatus> StatusLockedAsync(string kind, string name, CancellationToken cancellationToken)
    {
        byte[]? bytes = await ReadLockedAsync(kind, name, cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return SecretStatus.Absent;
        }

        try
        {
            return new SecretStatus(true, Fingerprint(KeyLocked(), bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private async ValueTask CheckCurrentAsync(string kind, string name, SecretStatus? expected, CancellationToken cancellationToken)
    {
        if (expected is not null && expected != await StatusLockedAsync(kind, name, cancellationToken).ConfigureAwait(false))
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, "The saved key changed while you were confirming. Review its current status and try again.");
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) =>
        DeleteCoreAsync(kind, name, null, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> DeleteIfUnchangedAsync(string kind, string name, SecretStatus expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return DeleteCoreAsync(kind, name, expected, cancellationToken);
    }

    private async ValueTask<bool> DeleteCoreAsync(string kind, string name, SecretStatus? expected, CancellationToken cancellationToken)
    {
        Check(kind, name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CheckCurrentAsync(kind, name, expected, cancellationToken).ConfigureAwait(false);
            string target = Target(kind, name);
            byte[]? stored = CredentialStore.Read(target);
            if (stored is not null)
            {
                CryptographicOperations.ZeroMemory(stored);
            }
            else if (await _journal.FindAsync(kind, name, cancellationToken).ConfigureAwait(false) is null)
            {
                return false;
            }

            // Clear any backing row before removing the preferred credential. Otherwise
            // an interrupted delete could uncover an older value from the journal.
            await _journal.DeletedAsync(kind, name, cancellationToken).ConfigureAwait(false);
            if (stored is not null)
            {
                CredentialStore.Delete(target);
            }

            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_key is { } key)
        {
            CryptographicOperations.ZeroMemory(key);
        }

        _gate.Dispose();
    }

    /// <summary>The value's UTF-8 bytes once the names and the value are within their limits; the caller clears them.</summary>
    private static byte[] Checked(string kind, string name, SecretValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Check(kind, name);
        byte[] bytes = value.Use(static span =>
        {
            var encoded = new byte[Encoding.UTF8.GetByteCount(span)];
            Encoding.UTF8.GetBytes(span, encoded);
            return encoded;
        });
        if (value.Length < Redactor.MinTold || bytes.Length > SecretNames.MaxValueBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new Ag1Exception(ErrorCodes.SecretInvalid, $"A secret is {Redactor.MinTold} characters to {SecretNames.MaxValueBytes} bytes; nothing was stored.");
        }

        return bytes;
    }

    private static void Check(string kind, string name)
    {
        if (SecretNames.Refusal(kind, name) is { } refusal)
        {
            throw new Ag1Exception(ErrorCodes.SecretInvalid, $"The secret cannot be kept: {refusal}.");
        }
    }

    private static string Fingerprint(byte[] key, byte[] value) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, value).AsSpan(0, 4));

    private static SecretValue Decode(byte[] bytes)
    {
        char[] chars = Encoding.UTF8.GetChars(bytes);
        try
        {
            return new SecretValue(chars);
        }
        finally
        {
            Array.Clear(chars);
        }
    }

    /// <summary>The value's bytes, from the Credential Manager or else the journal; the caller clears them.</summary>
    private async ValueTask<byte[]?> ReadLockedAsync(string kind, string name, CancellationToken cancellationToken)
    {
        if (CredentialStore.Read(Target(kind, name)) is { } stored)
        {
            return stored;
        }

        byte[]? cipher = await _journal.FindAsync(kind, name, cancellationToken).ConfigureAwait(false);
        return cipher is null ? null : Dpapi.Unprotect(cipher, _entropy);
    }

    /// <summary>The install's fingerprint key, made on first use; equal values in two installs have different fingerprints. Held under the gate.</summary>
    private byte[] KeyLocked()
    {
        if (_key is { } key)
        {
            return key;
        }

        string target = Target(KeyKind, KeyName);
        byte[]? stored = CredentialStore.Read(target);
        if (stored is not { Length: KeyBytes })
        {
            stored = RandomNumberGenerator.GetBytes(KeyBytes);
            CredentialStore.Write(target, stored);
        }

        _key = stored;
        return stored;
    }

    private string Target(string kind, string name) => $"{_prefix}/{kind}/{name}";
}
