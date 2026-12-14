namespace Ag1.Desktop.Presentation.Shell;

/// <summary>One level a model can think at (v11, stage D).</summary>
/// <param name="Key">The word the Host takes, for example <c>xhigh</c>.</param>
/// <param name="Label">The word the menu shows, for example <c>Extra high</c>.</param>
public sealed record ReasoningLevel(string Key, string Label);
