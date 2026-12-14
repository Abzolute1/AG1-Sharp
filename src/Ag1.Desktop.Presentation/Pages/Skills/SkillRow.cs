using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One skill on the Skills page (skills of 2026-12-10), as <c>skill.list</c> gives it: its name, what it does, where it comes from and
/// whether a model is given it, with the Host's own note when it is not served as it stands. Every word is the Host's or the skill's.
/// </summary>
public sealed record SkillRow(string Name, string Description, string Source, string State, string? Note, bool UserInvocable, string? ArgumentHint)
{
    /// <summary>Whether a model is given it now.</summary>
    public bool IsOn => string.Equals(State, SkillMethods.Enabled, StringComparison.Ordinal);

    /// <summary>Whether its switch can change it: a skill whose folder is unusable, or a bundled one not as shipped, cannot be turned on.</summary>
    public bool CanSwitch => !string.Equals(State, SkillMethods.Unusable, StringComparison.Ordinal)
        && !(string.Equals(State, SkillMethods.Changed, StringComparison.Ordinal) && string.Equals(Source, SkillMethods.Bundled, StringComparison.Ordinal));

    /// <summary>Where it comes from, in words: "Comes with AG1", "Installed in AG1", "From this project", "From your own folder".</summary>
    public string Origin => Source switch
    {
        SkillMethods.Bundled => "Comes with AG1",
        "ag1" => "Installed in AG1",
        "project" => "From a project's folder",
        "user" => "From your own skill folder",
        _ => Source,
    };

    /// <summary>The quiet line under its description: where it comes from, and why it is not given to a model when it is not.</summary>
    public string Line => State switch
    {
        SkillMethods.Changed when Note is { } note => Origin + " · not given to a model: " + note,
        SkillMethods.Changed => Origin + " · not given to a model: its folder changed since it was turned on; turn it on again to accept the change",
        SkillMethods.Unusable => Origin + " · cannot be used: " + Description,
        _ when Note is { } note && !string.Equals(Source, SkillMethods.Bundled, StringComparison.Ordinal) => Origin + " · " + note,
        _ => Origin,
    };

    /// <summary>The row of <paramref name="summary"/>.</summary>
    public static SkillRow Of(SkillSummaryBody summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new SkillRow(summary.Name, summary.Problem ?? summary.Description, summary.Source, summary.State, summary.Note, summary.UserInvocable, summary.ArgumentHint);
    }
}
