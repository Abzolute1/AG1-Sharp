namespace Ag1.Domain.GitHub;

/// <summary>
/// One row of the owner's GitHub access table: which repositories, for which models, how far.
/// </summary>
/// <param name="Repository"><c>*</c> for every repository, <c>owner/*</c> for every repository of one account or organisation, or <c>owner/name</c>.</param>
/// <param name="Model">
/// <c>*</c> for every model, <c>local</c> for models that run on this PC or the owner's own network, <c>cloud</c> for every other,
/// or one model by its profile id or its model name.
/// </param>
/// <param name="Access">How far the models it names may reach the repositories it names.</param>
/// <param name="Classes">
/// Under <see cref="GitHubAccess.Write"/>, the setting of each class of writes (2026-12-03, decision 3); null for
/// <see cref="GitHubClasses.Defaults"/>.
/// </param>
public sealed record GitHubAccessRule(string Repository, string Model, GitHubAccess Access, GitHubClasses? Classes = null)
{
    /// <summary>The setting of each class of writes, the defaults when the rule names none.</summary>
    public GitHubClasses ClassSettings => Classes ?? GitHubClasses.Defaults;

    /// <summary>The word for every repository and for every model.</summary>
    public const string Any = "*";

    /// <summary>The word for the models that run on this PC or the owner's own network.</summary>
    public const string LocalModels = "local";

    /// <summary>The word for the models a provider runs.</summary>
    public const string CloudModels = "cloud";

    /// <summary>How exactly the rule names repositories: 2 for one, 1 for one owner's, 0 for all.</summary>
    public int RepositoryExactness => string.Equals(Repository, Any, StringComparison.Ordinal) ? 0 : Repository.EndsWith("/*", StringComparison.Ordinal) ? 1 : 2;

    /// <summary>How exactly the rule names models: 2 for one, 1 for local or cloud, 0 for all.</summary>
    public int ModelExactness => string.Equals(Model, Any, StringComparison.Ordinal) ? 0 : Model is LocalModels or CloudModels ? 1 : 2;

    /// <summary>How exactly the rule names what it covers: the sum of the two, from 0 (the default) to 4.</summary>
    public int Exactness => RepositoryExactness + ModelExactness;

    /// <summary>Whether the rule covers <paramref name="repository"/> (<c>owner/name</c>), whatever the case of its letters.</summary>
    public bool CoversRepository(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return RepositoryExactness switch
        {
            0 => true,
            1 => repository.StartsWith(Repository[..^1], StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(repository, Repository, StringComparison.OrdinalIgnoreCase),
        };
    }

    /// <summary>Whether the rule covers <paramref name="model"/>; a session whose model is not known is covered only by rules for every model.</summary>
    public bool CoversModel(GitHubModel? model) => ModelExactness switch
    {
        0 => true,
        1 => model is not null && model.Local == string.Equals(Model, LocalModels, StringComparison.Ordinal),
        _ => model is not null && (string.Equals(model.Id, Model, StringComparison.OrdinalIgnoreCase) || string.Equals(model.Name, Model, StringComparison.OrdinalIgnoreCase)),
    };
}
