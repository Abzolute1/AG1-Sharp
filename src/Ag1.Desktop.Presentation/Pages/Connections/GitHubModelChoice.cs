using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model, or one kind of model, a repository's exception can name (Settings → GitHub): what the rule says (<c>local</c>,
/// <c>cloud</c>, or a profile's id), the name a person reads, and whether it runs on this PC.
/// </summary>
/// <param name="Rule">What the rule names: <c>local</c>, <c>cloud</c>, a profile's id, or a model's name as the owner typed it.</param>
/// <param name="Name">Its name in words.</param>
/// <param name="Local">Whether it runs on this PC or the owner's own network; for a name typed by hand, not known and taken as false.</param>
/// <param name="Known">Whether this is one of the owner's models or kinds, rather than a name typed by hand.</param>
public sealed record GitHubModelChoice(string Rule, string Name, bool Local, bool Known = true)
{
    /// <summary>The models on this PC, as one choice.</summary>
    public static GitHubModelChoice OnThisPc { get; } = new(GitHubAccessRule.LocalModels, "Models on this PC", Local: true);

    /// <summary>The cloud models, as one choice.</summary>
    public static GitHubModelChoice Cloud { get; } = new(GitHubAccessRule.CloudModels, "Cloud models", Local: false);

    /// <summary>The choice among <paramref name="models"/> a rule's model names, by its rule word or its name; one typed by hand otherwise.</summary>
    public static GitHubModelChoice Of(IEnumerable<GitHubModelChoice> models, string model) =>
        models.FirstOrDefault(choice => string.Equals(choice.Rule, model, StringComparison.OrdinalIgnoreCase) || (!choice.IsKind && string.Equals(choice.Name, model, StringComparison.OrdinalIgnoreCase)))
        ?? new GitHubModelChoice(model, model, Local: false, Known: false);

    /// <summary>
    /// The choices an exception can name: the two kinds, then the owner's models from the Host; null when the Host gives no list (an
    /// exception then names a model by the name the owner types).
    /// </summary>
    public static async Task<IReadOnlyList<GitHubModelChoice>?> ReadAsync(ISettingsCalls calls, CancellationToken cancellationToken)
    {
        try
        {
            ModelListBody listed = await RosterModel.ReadAsync(calls, cancellationToken).ConfigureAwait(false);
            GitHubModelChoice[] owned = [.. RosterModel.Of(listed).Select(static model => new GitHubModelChoice(model.Id, model.Name, model.Profile.Local || model.Profile.Private == true))];
            return [OnThisPc, Cloud, .. owned];
        }
        catch (HostCallException)
        {
            return null;
        }
    }

    /// <summary>Whether this choice is a kind of model rather than one model.</summary>
    public bool IsKind => Rule is GitHubAccessRule.LocalModels or GitHubAccessRule.CloudModels;

    /// <summary>The model the access table is asked about for this choice: a kind is any model of that kind.</summary>
    public GitHubModel Model => IsKind ? new GitHubModel(string.Empty, string.Empty, Local) : new GitHubModel(Rule, Name, Local);
}
