using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tools;

/// <summary>The byte forms of a tool catalog.</summary>
public static class ToolCatalogCodec
{
    /// <summary>The whole catalog as a JSON array, every field of every entry present.</summary>
    public static byte[] Encode(IReadOnlyList<ToolCatalogEntry> entries) =>
        JsonSerializer.SerializeToUtf8Bytes(entries, ToolsJsonContext.Default.IReadOnlyListToolCatalogEntry);

    /// <summary>The digest of the tool surface a turn offers: the canonical definitions the model sees, in order.</summary>
    public static Sha256Digest SurfaceDigest(IReadOnlyList<ToolDefinition> tools) => Sha256Digest.Compute(ModelCodec.EncodeTools(tools));
}
