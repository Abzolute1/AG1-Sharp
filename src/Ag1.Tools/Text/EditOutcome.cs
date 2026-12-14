using Ag1.Contracts.Tools;

namespace Ag1.Tools.Text;

/// <summary>What applying a list of edits to a text gave.</summary>
/// <param name="Text">The text after all edits; the text before them when an edit failed.</param>
/// <param name="Replacements">How many replacements were made.</param>
/// <param name="Failure">Why an edit could not be applied; null when all were.</param>
/// <param name="FailedEdit">The index of the first edit that failed; -1 when none did.</param>
/// <param name="Candidates">For an edit whose text was not found: up to three places that match it once whitespace is ignored.</param>
/// <param name="Checks">Each edit as checked: where it applies, or why it cannot (2026-12-11).</param>
public sealed record EditOutcome(string Text, int Replacements, ToolFailure? Failure, int FailedEdit, IReadOnlyList<EditCandidate> Candidates, IReadOnlyList<EditCheck> Checks);
