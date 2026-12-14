namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A goal's first prompt is the Kernel's statement of it to the model (<c>GoalSpec.Statement</c>): "Goal: ", the owner's objective and
/// criteria, then lines written for the model alone: the mode ("Mode: direct."), whether tests may change, and whether it is rigorous.
/// The owner's message shows the owner's words, so those last lines are left out of it (the craft audit of 2026-12-11). A plan-first
/// goal's mode line goes on to name the goal's specification files, so it is known by how it begins.
/// </summary>
internal static class GoalStatement
{
    private const string Lead = "Goal: ";

    /// <summary>The Kernel's own lines, as <c>GoalSpec.Statement</c> writes them after the objective and the criteria.</summary>
    internal static readonly string[] KernelLines =
    [
        "Mode: direct.",
        "Tests may be changed for this goal.",
        "Rigorous: where a verifier can measure it, the goal completes only once a strength check shows that the tests notice small changes of the code; the goal's verifiers say which apply.",
    ];

    /// <summary>How the Kernel's line for a plan-first goal begins; what follows tells the model how to draft and names the specification.</summary>
    internal const string PlanFirstLead = "Mode: plan first. Read and investigate only; nothing can change the workspace until the user accepts the plan.";

    /// <summary><paramref name="words"/> without the Kernel's lines at its end when it is a goal's statement; any other message as it is.</summary>
    public static string Shown(string words)
    {
        if (!words.StartsWith(Lead, StringComparison.Ordinal))
        {
            return words;
        }

        string[] lines = words.TrimEnd('\n').Split('\n');
        int end = lines.Length;
        while (end > 1 && (KernelLines.Contains(lines[end - 1], StringComparer.Ordinal) || lines[end - 1].StartsWith(PlanFirstLead, StringComparison.Ordinal)))
        {
            end--;
        }

        return end == lines.Length ? words : string.Join('\n', lines[..end]);
    }
}
