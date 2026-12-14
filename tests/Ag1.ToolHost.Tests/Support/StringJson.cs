using System.Text.Json.Serialization;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>Writes a string as JSON text, for building tool arguments in tests.</summary>
[JsonSerializable(typeof(string))]
internal sealed partial class StringJson : JsonSerializerContext;
