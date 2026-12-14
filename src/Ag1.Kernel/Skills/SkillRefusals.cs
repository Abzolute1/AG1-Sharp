namespace Ag1.Kernel.Skills;

/// <summary>
/// What the model is told when a skill it asks for is not given (skills of 2026-12-10): one sentence for each case, which says which it is
/// and what the model can do, which is mostly to go on without it and say so to the user.
/// </summary>
public static class SkillRefusals
{
    /// <summary>For a session that is given no skills: a subagent's, or one of a Host without them.</summary>
    public const string NoSkills = "This session is given no skills; go on without them.";

    /// <summary>The refusal for what <paramref name="lookup"/> found.</summary>
    public static string Of(SkillLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        string name = lookup.Name;
        return lookup.State switch
        {
            SkillLookupState.Unknown => $"No skill named {name} is installed; go on without it, and tell the user if they expected it.",
            SkillLookupState.Disabled => $"The skill {name} is installed but the user has not enabled it; go on without it, and tell the user they can enable it.",
            SkillLookupState.Changed => $"The skill {name} changed after the user enabled it, so it is not given until they enable it again; go on without it, and tell the user.",
            SkillLookupState.OwnerOnly => $"The skill {name} is one only the user starts, with /{name}; go on without it, and tell the user they can run /{name} if it would help.",
            SkillLookupState.Unusable => $"The skill {name} cannot be used ({lookup.Problem}); go on without it, and tell the user.",
            SkillLookupState.NoFile => $"The skill {name} has no file {lookup.File}; {(lookup.Files.Count == 0 ? "it has no file but its instructions, read {\"path\":\"skill:" + name + "\"}" : "its files are " + string.Join(", ", lookup.Files))}.",
            _ => $"The skill {name} could not be read; go on without it.",
        };
    }

    /// <summary>For a path after <c>skill:</c> that names no skill.</summary>
    public static string BadPath(string path) =>
        $"skill:{path} does not name a skill; give its name as the skills list shows it, as in skill:name, or a file of it, as in skill:name/references/guide.md.";

    /// <summary>For a file that is not UTF-8 text.</summary>
    public static string NotText(string name, string? file) => $"{Called(name, file)} is not UTF-8 text, so read cannot show it.";

    /// <summary>How a sentence names the skill's instructions or one of its files.</summary>
    public static string Called(string name, string? file) => file is null ? $"The instructions of the skill {name}" : $"The file {file} of the skill {name}";
}
