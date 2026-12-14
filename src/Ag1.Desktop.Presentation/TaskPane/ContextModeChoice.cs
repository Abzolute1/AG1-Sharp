namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>A working-memory choice of the Context section's menu (the owner's "Lean / Balanced / Roomy" of 2026-12-02).</summary>
/// <param name="Mode">The wire name: <c>auto</c>, <c>lean</c>, <c>balanced</c> or <c>roomy</c>.</param>
/// <param name="Label">Its name in the menu.</param>
/// <param name="Trade">Its one line on the trade; for Auto, the Host's own reason replaces it when there is one.</param>
public sealed record ContextModeChoice(string Mode, string Label, string Trade);
