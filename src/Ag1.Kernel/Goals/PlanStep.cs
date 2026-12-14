namespace Ag1.Kernel.Goals;

/// <summary>
/// One step of a goal's plan (2026-12-10): what it is, what it produces, how it is checked, what it comes after, where the
/// specification says so, and the group it closes with others.
/// </summary>
/// <param name="Id">Its id, which the plan's other steps and its to-do item name.</param>
/// <param name="Text">What the step is, in one line.</param>
/// <param name="Produces">The files it produces, relative to the workspace root.</param>
/// <param name="Exports">For code, the names the files it produces must export, as the specification gives them.</param>
/// <param name="Check">The shell command whose exit 0 shows the step is done; null when a pinned verifier checks it.</param>
/// <param name="Expect">Text the check's output must contain; null when exit 0 is enough.</param>
/// <param name="Verifier">The pinned verifier that checks it, instead of a command.</param>
/// <param name="After">The ids of the steps it depends on.</param>
/// <param name="Spec">Where the specification says so: <c>FILE:first-last</c> or <c>FILE:line</c>.</param>
/// <param name="Group">The group or phase it belongs to; the end of a group is a natural point to look at the plan again.</param>
/// <param name="Cancelled">Why it was cancelled once the plan was accepted; null for a step that stands.</param>
internal sealed record PlanStep(
    string Id,
    string Text,
    IReadOnlyList<string> Produces,
    IReadOnlyList<string> Exports,
    string? Check,
    string? Expect,
    string? Verifier,
    IReadOnlyList<string> After,
    IReadOnlyList<string> Spec,
    string? Group,
    string? Cancelled = null);
