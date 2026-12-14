using System.Text.Json;

namespace Ag1.Contracts.Ipc;

/// <summary>The envelope exactly as it appears on the wire, before its fields are validated.</summary>
internal sealed record EnvelopeWire(int V, string Kind, string Id, string? Method = null, JsonElement? Body = null);
