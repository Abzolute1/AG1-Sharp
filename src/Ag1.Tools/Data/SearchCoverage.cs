namespace Ag1.Tools.Data;

/// <summary>
/// What a <c>grep</c> or <c>find</c> left out of its walk (audit T6, T15): the folders and files its ignore rules left
/// out, the first of them by name, and why other folders were not searched in full.
/// </summary>
/// <param name="Ignored">How many folders and files the ignore rules left out; a folder counts once, with all it holds.</param>
/// <param name="IgnoredExamples">The first few of them, relative to the workspace root; a folder ends in <c>/</c>.</param>
/// <param name="Notes">Each other reason the walk was not complete, in words.</param>
public sealed record SearchCoverage(int Ignored, IReadOnlyList<string> IgnoredExamples, IReadOnlyList<string> Notes);
