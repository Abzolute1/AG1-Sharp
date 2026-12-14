namespace Ag1.Host.Providers;

/// <summary>
/// <c>provider-choices.json</c> beside it (P1): the model each session was given, which it keeps until the owner switches it, and
/// drops when it is closed; and the reasoning level the owner gives new sessions of each model (2026-12-03). The Host alone writes it.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Sessions">Each session's choice, by the session's id.</param>
/// <param name="Levels">The reasoning level of new sessions of each model, by the profile's id; absent for none set.</param>
internal sealed record ChoicesFileBody(int Version, IReadOnlyDictionary<string, SessionChoice>? Sessions = null, IReadOnlyDictionary<string, string>? Levels = null);
