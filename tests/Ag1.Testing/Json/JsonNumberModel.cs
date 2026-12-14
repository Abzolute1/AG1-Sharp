namespace Ag1.Testing.Json;

/// <summary>A number, held as its exact token because canonical JSON never reparses numbers.</summary>
public sealed record JsonNumberModel(string Token) : JsonModel;
