namespace Ag1.Kernel.Skills;

/// <summary>
/// What AG1 does with each field a skill's front matter may have (skills of 2026-12-10), against the published format
/// (https://agentskills.io/specification) and Claude Code's additions (https://code.claude.com/docs/en/skills): the fields it honours,
/// those it shows the owner only, and those it ignores, each with the note the owner is shown. No field can grant a tool or a permission,
/// choose another model, run a hook or a command, or change the sandbox.
/// </summary>
public static class SkillFields
{
    /// <summary>The fields AG1 acts on.</summary>
    public static IReadOnlyList<string> Honoured { get; } =
        ["name", "description", "when_to_use", "disable-model-invocation", "user-invocable", "argument-hint", "arguments"];

    /// <summary>The fields AG1 shows the owner and never the model.</summary>
    public static IReadOnlyList<string> Shown { get; } = ["license", "compatibility", "metadata"];

    /// <summary>The fields AG1 reads and does not act on, with why, in the owner's words.</summary>
    public static IReadOnlyDictionary<string, string> Ignored { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["allowed-tools"] = "allowed-tools is ignored: a skill grants no tool or permission in AG1, so the tools it names are asked about as any other call is",
        ["disallowed-tools"] = "disallowed-tools is ignored: AG1 does not change the tools a model is offered for a skill",
        ["model"] = "model is ignored: AG1 does not switch models for a skill",
        ["effort"] = "effort is ignored: AG1 does not change the model's effort for a skill",
        ["context"] = "context is ignored: AG1 does not run a skill in a subagent; the model reads it in the session",
        ["agent"] = "agent is ignored: AG1 does not run a skill in a subagent",
        ["hooks"] = "hooks is ignored: AG1 runs no hook from a skill",
        ["paths"] = "paths is ignored: AG1 does not load a skill by the files a session touches",
        ["shell"] = "shell is ignored: a skill's commands run in AG1's sandbox like any other command",
    };

    /// <summary>The note for a field AG1 does not know at all.</summary>
    public static string Unknown(string field) => $"{field} is not a field AG1 knows, so it is ignored";
}
