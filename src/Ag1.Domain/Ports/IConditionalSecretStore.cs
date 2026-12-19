using Ag1.Domain.Secrets;

namespace Ag1.Domain.Ports;

/// <summary>Commit a change only if the current status still matches what the owner reviewed.</summary>
public interface IConditionalSecretStore : ISecretStore
{
    /// <summary>Checks the expected status and writes in the same critical section.</summary>
    ValueTask<SecretStatus> SetIfUnchangedAsync(string kind, string name, SecretValue value, SecretStatus expected, CancellationToken cancellationToken);

    /// <summary>Checks the expected status and removes the reviewed value in the same critical section.</summary>
    ValueTask<bool> DeleteIfUnchangedAsync(string kind, string name, SecretStatus expected, CancellationToken cancellationToken);
}
