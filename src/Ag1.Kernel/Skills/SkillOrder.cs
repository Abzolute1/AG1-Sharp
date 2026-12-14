using System.Text.Json;

namespace Ag1.Kernel.Skills;

/// <summary>
/// What a <c>read</c> whose path starts with <c>skill:</c> asks for (skills of 2026-12-10): a skill's instructions, <c>skill:name</c>, or
/// one of its files, <c>skill:name/references/guide.md</c>, from a line and for a number of lines as any read.
/// </summary>
/// <param name="Path">What follows <c>skill:</c>, as the model gave it.</param>
/// <param name="Name">The skill's name; null when the path names none.</param>
/// <param name="File">The file below the skill's folder, with forward slashes; null for its instructions.</param>
/// <param name="Offset">The first line, from 1; null for the first.</param>
/// <param name="Limit">The most lines; null for as many as one read gives.</param>
internal sealed record SkillOrder(string Path, string? Name, string? File, int? Offset, int? Limit)
{
    /// <summary>What a path that names a skill starts with.</summary>
    public const string Prefix = "skill:";

    /// <summary>
    /// The folder of a session's directory where its skills are, as <c>${CLAUDE_SKILL_DIR}</c> names them (skills of 2026-12-10): a read of
    /// a path through it reads that file of the skill, served as the skill's files are.
    /// </summary>
    public const string StagedFolder = "\\skills-staged\\";

    /// <summary>Where in <paramref name="path"/> the name of a staged skill starts; -1 when it does not go through the staged folder.</summary>
    public static int StagedName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        int at = path.Replace('/', '\\').IndexOf(StagedFolder, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? -1 : at + StagedFolder.Length;
    }

    /// <summary>The order in a <c>read</c> call's arguments; null when its path does not start with <c>skill:</c>.</summary>
    public static SkillOrder? Of(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("path", out JsonElement path) || path.ValueKind != JsonValueKind.String
            || path.GetString() is not { } text)
        {
            return null;
        }

        int staged = StagedName(text);
        if (staged < 0 && !text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = text[(staged < 0 ? Prefix.Length : staged)..].Replace('\\', '/');
        int slash = rest.IndexOf('/', StringComparison.Ordinal);
        string name = slash < 0 ? rest : rest[..slash];
        string? file = slash < 0 ? null : rest[(slash + 1)..].TrimEnd('/');
        bool named = SkillName.IsValid(name) && (file is null || (file.Length is > 0 and <= 1024 && file.Split('/').All(static part => part is { Length: > 0 } and not "." and not "..")));
        return new SkillOrder(rest, named ? name : null, named && file is not ("" or "SKILL.md") ? file : null, Number(arguments, "offset"), Number(arguments, "limit"));
    }

    private static int? Number(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : null;
}
