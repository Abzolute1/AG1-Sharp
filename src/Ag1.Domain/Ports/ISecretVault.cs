using Ag1.Domain.Secrets;

namespace Ag1.Domain.Ports;

/// <summary>
/// Where keys are kept (design spec §5.4, P5.4 contract 3; plan revision 61, C2): a key is asked for by reference, at the
/// moment it is sent. The production adapter is P6's; P5's tests use <c>InMemoryVault</c>. A vault tells the
/// <see cref="Redactor"/> of every value before it hands the value out.
/// </summary>
public interface ISecretVault
{
    /// <summary>The value stored under <paramref name="secretRef"/>, or null when there is none. The caller disposes it.</summary>
    ValueTask<SecretValue?> TryGetAsync(string secretRef, CancellationToken cancellationToken);
}
