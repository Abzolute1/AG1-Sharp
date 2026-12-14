using System.Text.Json.Serialization;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>Writes a path as a JSON string for the hostile-path tests.</summary>
[JsonSerializable(typeof(string))]
internal sealed partial class PathJson : JsonSerializerContext;
