namespace Ag1.Kernel.Skills;

/// <summary>What <see cref="FrontMatterReader"/> made of a <c>SKILL.md</c>: its fields in their order, its body, and what it noticed.</summary>
/// <param name="Fields">The fields by name; a field given twice holds its last value.</param>
/// <param name="Body">The Markdown after the front matter, with LF line ends, no blank start and no blank end.</param>
/// <param name="Notes">What the reader passed over or took leniently, in plain words for the owner.</param>
public sealed record FrontMatterRead(IReadOnlyDictionary<string, FrontMatterValue> Fields, string Body, IReadOnlyList<string> Notes);
