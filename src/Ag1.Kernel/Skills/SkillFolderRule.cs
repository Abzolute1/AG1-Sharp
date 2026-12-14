namespace Ag1.Kernel.Skills;

/// <summary>
/// What of a skill's folder reaches the model (skills of 2026-12-10): every file but a top-level <c>README.md</c> and anything below a
/// top-level <c>selftest</c> folder, which are the maintainers'. Those are neither listed to the model, read with <c>skill:</c>, nor copied
/// into the sandbox; they still count in the folder's digest, so a change to them is a change to the skill.
/// </summary>
public static class SkillFolderRule
{
    /// <summary>Whether the file at <paramref name="path"/>, below the skill's folder with forward slashes, reaches the model.</summary>
    public static bool Reaches(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return !string.Equals(path, "README.md", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("selftest/", StringComparison.OrdinalIgnoreCase);
    }
}
