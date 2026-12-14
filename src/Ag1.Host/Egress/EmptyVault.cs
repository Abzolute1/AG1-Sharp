using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Egress;

/// <summary>
/// A vault that holds no key (plan revision 68, design notes C2), so a profile that needs
/// one fails its request with <c>SecretUnavailable</c> before anything is sent. It was the installed Host's until P6's
/// vault (plan revision 90, C35); the tests compose it still. A key is never read from an environment variable or a
/// file in its place.
/// </summary>
internal sealed class EmptyVault : ISecretVault
{
    /// <inheritdoc />
    public ValueTask<SecretValue?> TryGetAsync(string secretRef, CancellationToken cancellationToken) => ValueTask.FromResult<SecretValue?>(null);
}
