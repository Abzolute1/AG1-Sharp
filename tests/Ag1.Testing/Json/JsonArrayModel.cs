namespace Ag1.Testing.Json;

/// <summary>An array.</summary>
public sealed record JsonArrayModel(IReadOnlyList<JsonModel> Items) : JsonModel;
