namespace Ag1.Host.LocalModels.Settings;

/// <summary>One setting a model's page shows: what it is called, what it does in one plain line, and the values it takes.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Label">Its name.</param>
/// <param name="Explanation">What it does.</param>
/// <param name="Kind"><c>number</c>, <c>fraction</c>, <c>choice</c>, <c>switch</c> or <c>text</c>.</param>
/// <param name="Minimum">The least a number or fraction may be.</param>
/// <param name="Maximum">The most it may be.</param>
/// <param name="Choices">The values of a choice (a switch takes <c>on</c> and <c>off</c>).</param>
/// <param name="Advanced">Whether a page shows it under Advanced.</param>
/// <param name="Flags">The <c>llama-server</c> flags it is written as, which extra arguments may not repeat.</param>
internal sealed record SettingDefinition(string Key, string Label, string Explanation, string Kind, double Minimum, double Maximum, IReadOnlyList<string>? Choices, bool Advanced, IReadOnlyList<string> Flags);
