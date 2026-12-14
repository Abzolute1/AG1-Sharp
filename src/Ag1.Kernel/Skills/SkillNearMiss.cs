using System.Text.Json;

namespace Ag1.Kernel.Skills;

/// <summary>
/// A read that was meant for a skill and missed its form (skills of 2026-12-10). A local model may take <c>skill:</c> loosely, as one took
/// the shell's drive <c>ws:</c> for a folder: <c>skill/name</c>, <c>skills/name/SKILL.md</c>, <c>.claude/skills/name</c>, or
/// <c>skill:Release_Notes</c>. Only <c>skill:name</c> and <c>skill:name/SKILL.md</c> read a skill; a workspace path is always read as one,
/// since a project may hold such a folder. When such a read fails and one of its parts names a skill the session is given, the model is
/// told, in one line, the exact form to use.
/// </summary>
public static class SkillNearMiss
{
    /// <summary>The skill <paramref name="path"/> seems to name, of those <paramref name="shelf"/> shows the model; null for none.</summary>
    public static string? NameIn(SkillShelf? shelf, string? path)
    {
        if (shelf is null || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        HashSet<string> names = [.. shelf.Listed.Select(static skill => skill.Name)];
        string loose = path.Trim().Replace('\\', '/');
        loose = loose.StartsWith("skill:", StringComparison.OrdinalIgnoreCase) ? loose[6..] : loose;
        foreach (string part in loose.Split('/', ':'))
        {
            string name = part.Trim().ToLowerInvariant().Replace('_', '-').Replace(' ', '-');
            if (names.Contains(name))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>The line that gives the exact form to read the skill <paramref name="name"/>.</summary>
    public static string Line(string name) => $"To read the skill {name}, use exactly read {{\"path\":\"skill:{name}\"}}.";

    /// <summary>
    /// For a <c>read</c> of the workspace that failed: the line that gives the exact form when its path seems to name one of the skills
    /// <paramref name="shelf"/> shows the model and looks like a skill's path; null otherwise.
    /// </summary>
    public static string? Hint(string tool, JsonElement arguments, SkillShelf? shelf)
    {
        if (!string.Equals(tool, SkillReads.ReadTool, StringComparison.Ordinal) || arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("path", out JsonElement path) || path.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string text = path.GetString()!.Replace('\\', '/');
        bool shaped = text.Contains("skill", StringComparison.OrdinalIgnoreCase);
        return shaped && NameIn(shelf, text) is { } name ? Line(name) + "\n" : null;
    }
}
