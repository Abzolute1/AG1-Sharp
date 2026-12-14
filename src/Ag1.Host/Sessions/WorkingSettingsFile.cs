namespace Ag1.Host.Sessions;

/// <summary><c>context-memory.json</c> (context pass 2B): the owner's working-memory settings of models and of sessions.</summary>
/// <param name="Version">1.</param>
/// <param name="Models">By profile id: the setting of a model's sessions.</param>
/// <param name="Sessions">By session id: a session's own setting, which outranks its model's.</param>
internal sealed record WorkingSettingsFile(int Version, IReadOnlyDictionary<string, WorkingEntry>? Models = null, IReadOnlyDictionary<string, WorkingEntry>? Sessions = null);
