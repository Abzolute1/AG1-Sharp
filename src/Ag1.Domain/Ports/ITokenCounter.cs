using Ag1.Domain.Providers;

namespace Ag1.Domain.Ports;

/// <summary>
/// The exact count of a text's tokens by a model's own tokenizer, where its server offers one (design spec P5.4
/// contract 10, AS-21, T-72; plan revision 65, design notes C4).
/// </summary>
public interface ITokenCounter
{
    /// <summary>
    /// How many tokens <paramref name="text"/> is to the model <paramref name="profile"/> names, or null when there is no
    /// count, so that the estimate stands. No failure is thrown; only the caller's cancellation propagates.
    /// </summary>
    Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken);
}
