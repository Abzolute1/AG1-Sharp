namespace Ag1.Host.LocalModels.Backends;

/// <summary>The form of <c>local\backends.json</c>: every backend, and the default.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Backends">Every backend, in the order they came.</param>
/// <param name="DefaultId">The default; null when there is none.</param>
/// <param name="Next">The number the next backend's id takes: ids are never reused.</param>
internal sealed record BackendsFile(int Version, IReadOnlyList<BackendEntry>? Backends = null, string? DefaultId = null, int Next = 1);
