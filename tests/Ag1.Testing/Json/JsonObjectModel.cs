namespace Ag1.Testing.Json;

/// <summary>An object. Member names are distinct.</summary>
public sealed record JsonObjectModel(IReadOnlyList<KeyValuePair<string, JsonModel>> Members) : JsonModel;
