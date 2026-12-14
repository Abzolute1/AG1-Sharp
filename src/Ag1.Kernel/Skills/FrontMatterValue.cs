namespace Ag1.Kernel.Skills;

/// <summary>
/// One field of a skill's front matter as the reader took it (skills of 2026-12-10): a text, a map of texts (<c>metadata</c>, <c>hooks</c>),
/// or a list of texts (a list form of <c>allowed-tools</c>, <c>paths</c> or <c>arguments</c>). Exactly one of the three is set.
/// </summary>
/// <param name="Text">The field's text; null when it is a map or a list.</param>
/// <param name="Map">The field's entries, in their order; null unless it is a map.</param>
/// <param name="List">The field's items, in their order; null unless it is a list.</param>
public sealed record FrontMatterValue(string? Text, IReadOnlyList<KeyValuePair<string, string>>? Map = null, IReadOnlyList<string>? List = null)
{
    /// <summary>The field as one text: its text, its list's items joined by a space, or null for a map.</summary>
    public string? AsText => Text ?? (List is { } items ? string.Join(' ', items) : null);
}
