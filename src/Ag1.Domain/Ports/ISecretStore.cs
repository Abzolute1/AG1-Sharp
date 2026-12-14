using Ag1.Domain.Secrets;

namespace Ag1.Domain.Ports;

/// <summary>
/// The owner's side of the vault (P6.4 contract 5; plan revision 90, C35): a value is set, its presence asked for, or it
/// is removed. Nothing here hands a value back; that is <see cref="ISecretVault"/>'s, at the moment a key is sent.
/// </summary>
public interface ISecretStore
{
    /// <summary>Stores <paramref name="value"/> under <paramref name="kind"/>/<paramref name="name"/>, replacing any, and tells the redactor of it.</summary>
    /// <exception cref="Errors.Ag1Exception"><c>SecretInvalid</c> when a name or the value breaks its limits; <c>VaultFailed</c> when Windows refused.</exception>
    ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken);

    /// <summary>
    /// The fingerprint <paramref name="value"/> would have under <paramref name="kind"/>/<paramref name="name"/>, checked as a
    /// set checks it and stored nowhere: what the owner is shown before it is stored.
    /// </summary>
    /// <exception cref="Errors.Ag1Exception"><c>SecretInvalid</c> when a name or the value breaks its limits.</exception>
    ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken);

    /// <summary>Whether a value is stored, and its fingerprint.</summary>
    ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken);

    /// <summary>Removes the value wherever it is kept; false when there was none.</summary>
    ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken);
}
