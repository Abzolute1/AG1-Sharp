using Ag1.Contracts.Ipc;

namespace Ag1.Host.Providers;

/// <summary>What a key check found.</summary>
/// <param name="Check">A <see cref="ProviderWords"/> check word.</param>
/// <param name="Words">The provider's words about a failure, cleaned; null when it did not fail.</param>
/// <param name="Models">The models its list named; null when it was not read.</param>
/// <param name="Complete">Whether that list was whole.</param>
internal sealed record CheckResult(string Check, string? Words, IReadOnlyList<ListedModel>? Models, bool Complete);
