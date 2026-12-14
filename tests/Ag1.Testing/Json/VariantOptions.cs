namespace Ag1.Testing.Json;

/// <summary>Which freedoms <see cref="JsonModelRenderer.RenderVariant"/> may use.</summary>
/// <param name="ShuffleMembers">Emit object members in a random order.</param>
/// <param name="Whitespace">Insert insignificant whitespace between tokens.</param>
/// <param name="Escapes">Spell characters with optional escapes.</param>
public sealed record VariantOptions(bool ShuffleMembers, bool Whitespace, bool Escapes)
{
    /// <summary>Every freedom at once.</summary>
    public static VariantOptions All { get; } = new(ShuffleMembers: true, Whitespace: true, Escapes: true);
}
