namespace Ag1.Tools.Arguments;

/// <summary>One replacement of the <c>edit</c> tool.</summary>
/// <param name="OldText">The text to find, exactly.</param>
/// <param name="NewText">The text to put in its place.</param>
/// <param name="ReplaceAll">Whether every occurrence is replaced; otherwise there must be exactly one.</param>
public sealed record EditStep(string OldText, string NewText, bool? ReplaceAll = null);
