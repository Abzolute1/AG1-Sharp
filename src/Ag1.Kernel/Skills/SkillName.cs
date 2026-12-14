namespace Ag1.Kernel.Skills;

/// <summary>
/// The name of a skill as the Agent Skills format defines it (https://agentskills.io/specification): 1 to 64 characters of
/// <c>a-z</c>, <c>0-9</c> and <c>-</c>, neither starting nor ending with a hyphen and with no two hyphens together. It is how the owner
/// types the skill (<c>/name</c>) and how the model reads it (<c>skill:name</c>), so a name outside these rules is refused, never mended.
/// </summary>
public static class SkillName
{
    /// <summary>The longest name.</summary>
    public const int MaxLength = 64;

    /// <summary>Whether <paramref name="name"/> is a skill's name.</summary>
    public static bool IsValid(string? name) => Problem(name) is null;

    /// <summary>What is wrong with <paramref name="name"/> in plain words; null when it is a skill's name.</summary>
    public static string? Problem(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "it has no name";
        }

        if (name.Length > MaxLength)
        {
            return $"its name is longer than {MaxLength} characters";
        }

        if (!name.All(static one => one is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
        {
            return $"its name '{Shown(name)}' has characters other than a-z, 0-9 and -";
        }

        return name[0] == '-' || name[^1] == '-' || name.Contains("--", StringComparison.Ordinal)
            ? $"its name '{name}' starts or ends with a hyphen or has two together"
            : null;
    }

    /// <summary>A name as a message may show it: at most 64 characters, no control characters.</summary>
    private static string Shown(string name) =>
        new([.. name.Take(MaxLength).Select(static one => char.IsControl(one) ? ' ' : one)]);
}
