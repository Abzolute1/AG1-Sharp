using System.Text.Json;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Memory;

/// <summary>One entry of a memory document (P4.4 contract 4).</summary>
/// <param name="Id">The entry.</param>
/// <param name="Kind">decision, style, breakage or fact.</param>
/// <param name="Text">What it says, at most 400 UTF-16 units.</param>
/// <param name="Core">Whether its priority is core rather than normal.</param>
/// <param name="Component">The part of the work it is about, when it says.</param>
/// <param name="Sources">Its references, at most 8.</param>
/// <param name="Active">Whether it is active rather than archived.</param>
/// <param name="CreatedUtc">When it was added.</param>
/// <param name="UpdatedUtc">When it last changed.</param>
/// <param name="By">Who wrote its text last, <c>owner</c> or <c>model</c> (owner memory of 2026-12-12); null for an entry written before either was kept.</param>
internal sealed record MemoryEntry(MemoryId Id, string Kind, string Text, bool Core, string? Component, IReadOnlyList<string> Sources, bool Active, string CreatedUtc, string UpdatedUtc, string? By = null)
{
    public void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("id", Id.ToString());
        writer.WriteString("kind", Kind);
        writer.WriteString("text", Text);
        writer.WriteString("priority", Core ? "core" : "normal");
        if (Component is not null)
        {
            writer.WriteString("component", Component);
        }

        writer.WriteStartArray("sources");
        foreach (string source in Sources)
        {
            writer.WriteStringValue(source);
        }

        writer.WriteEndArray();
        writer.WriteString("state", Active ? "active" : "archived");
        writer.WriteString("createdUtc", CreatedUtc);
        writer.WriteString("updatedUtc", UpdatedUtc);
        if (By is not null)
        {
            writer.WriteString("by", By);
        }

        writer.WriteEndObject();
    }

    public static MemoryEntry Read(JsonElement entry) => new(
        MemoryId.Parse(entry.GetProperty("id").GetString()!),
        entry.GetProperty("kind").GetString()!,
        entry.GetProperty("text").GetString()!,
        string.Equals(entry.GetProperty("priority").GetString(), "core", StringComparison.Ordinal),
        entry.TryGetProperty("component", out JsonElement component) ? component.GetString() : null,
        [.. entry.GetProperty("sources").EnumerateArray().Select(static source => source.GetString()!)],
        string.Equals(entry.GetProperty("state").GetString(), "active", StringComparison.Ordinal),
        entry.GetProperty("createdUtc").GetString()!,
        entry.GetProperty("updatedUtc").GetString()!,
        entry.TryGetProperty("by", out JsonElement by) ? by.GetString() : null);

    /// <summary>Value equality, including the sources one by one.</summary>
    public bool Equals(MemoryEntry? other) =>
        other is not null && Id == other.Id && string.Equals(Kind, other.Kind, StringComparison.Ordinal) && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && Core == other.Core && string.Equals(Component, other.Component, StringComparison.Ordinal) && Sources.SequenceEqual(other.Sources, StringComparer.Ordinal)
        && Active == other.Active && string.Equals(CreatedUtc, other.CreatedUtc, StringComparison.Ordinal) && string.Equals(UpdatedUtc, other.UpdatedUtc, StringComparison.Ordinal)
        && string.Equals(By, other.By, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Text);
}
