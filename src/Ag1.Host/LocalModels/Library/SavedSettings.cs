namespace Ag1.Host.LocalModels.Library;

/// <summary>A model's saved settings: the values the owner chose, by setting key, and the backend pinned to it.</summary>
/// <param name="Values">Each chosen value, as text, by key; a key that is absent follows the suggestion.</param>
/// <param name="BackendId">The backend this model always runs on; null for the default one.</param>
/// <param name="Exact">
/// True when the values are a whole command line the owner wrote and the harness adopted (<c>local-server.txt</c>, 2026-12-03): a
/// setting it does not name is left to llama.cpp's own default, never filled in with a suggestion, so the server starts with exactly
/// the owner's arguments. Null for an older library, where a model the import added is taken as exact; false otherwise.
/// </param>
internal sealed record SavedSettings(IReadOnlyDictionary<string, string>? Values = null, string? BackendId = null, bool? Exact = null);
