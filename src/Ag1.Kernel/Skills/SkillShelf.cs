namespace Ag1.Kernel.Skills;

/// <summary>
/// The skills a turn of a session is given (skills of 2026-12-10): the ones the Host serves, as it found them before the turn, and where
/// a read finds them. Two shelves are equal when they list the same skills from the same source, so a turn whose set is unchanged keeps
/// its options as they were.
/// </summary>
public sealed class SkillShelf : IEquatable<SkillShelf>
{
    /// <summary>A shelf of <paramref name="skills"/>, read through <paramref name="source"/>.</summary>
    public SkillShelf(IReadOnlyList<SkillListing> skills, ISkillSource source)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(source);
        Skills = [.. skills.OrderBy(static skill => skill.Name, StringComparer.Ordinal)];
        Source = source;
    }

    /// <summary>Every skill served, by name: those the model is shown and those only the owner invokes.</summary>
    public IReadOnlyList<SkillListing> Skills { get; }

    /// <summary>Where a read finds them.</summary>
    public ISkillSource Source { get; }

    /// <summary>The skills the model is shown, by name.</summary>
    public IEnumerable<SkillListing> Listed => Skills.Where(static skill => skill.ModelInvocable);

    /// <inheritdoc />
    public bool Equals(SkillShelf? other) =>
        other is not null && ReferenceEquals(Source, other.Source) && Skills.SequenceEqual(other.Skills);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SkillShelf);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Skills.Count, Skills.Count == 0 ? 0 : StringComparer.Ordinal.GetHashCode(Skills[0].Name));
}
