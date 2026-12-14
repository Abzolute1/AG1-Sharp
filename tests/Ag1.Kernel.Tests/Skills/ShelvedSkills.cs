using System.Text;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Skills;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>A source of skills held in memory, each in the state a test gives it; it counts the looks.</summary>
internal sealed class ShelvedSkills : ISkillSource
{
    private readonly Dictionary<string, (SkillLookupState State, string Text, Dictionary<string, string> Files)> _skills = new(StringComparer.Ordinal);

    /// <summary>How many times a turn looked a skill up.</summary>
    public int Looks { get; private set; }

    /// <summary>Puts a skill on the shelf whose <c>SKILL.md</c> is <paramref name="text"/>.</summary>
    public ShelvedSkills Add(string name, string text, SkillLookupState state = SkillLookupState.Served, params (string Path, string Text)[] files)
    {
        _skills[name] = (state, text, files.ToDictionary(static file => file.Path, static file => file.Text, StringComparer.Ordinal));
        return this;
    }

    /// <summary>The digest a served skill named <paramref name="name"/> has.</summary>
    public static string DigestOf(string name) => Sha256Digest.Compute(Encoding.UTF8.GetBytes(name)).ToString();

    /// <summary>A shelf of every skill, read here; <paramref name="modelInvocable"/> says whether the model is shown them.</summary>
    public SkillShelf Shelf(bool modelInvocable = true) =>
        new([.. _skills.Keys.Select(name => new SkillListing(name, "Use for " + name + ".", DigestOf(name), modelInvocable))], this);

    /// <inheritdoc />
    public SkillLookup Look(string name, string? file)
    {
        Looks++;
        if (!_skills.TryGetValue(name, out var skill))
        {
            return new SkillLookup(SkillLookupState.Unknown, name) { File = file };
        }

        var lookup = new SkillLookup(skill.State, name) { File = file, Files = [.. skill.Files.Keys], Problem = "its SKILL.md has no description" };
        if (skill.State != SkillLookupState.Served)
        {
            return lookup;
        }

        lookup = lookup with { Digest = DigestOf(name) };
        if (file is null)
        {
            return lookup with { Bytes = Encoding.UTF8.GetBytes(skill.Text) };
        }

        return skill.Files.TryGetValue(file, out string? text)
            ? lookup with { Bytes = Encoding.UTF8.GetBytes(text) }
            : lookup with { State = SkillLookupState.NoFile };
    }
}
