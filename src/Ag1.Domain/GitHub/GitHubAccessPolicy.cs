namespace Ag1.Domain.GitHub;

/// <summary>
/// The owner's GitHub access table (2026-12-03): a default for every repository and every model, rules that name repositories, models, or
/// both, and a cap for the models on this PC and one for cloud models. The rule that names a request most exactly decides it; of two that
/// name it equally exactly, the stricter decides, class by class. The default is the least exact rule there is (every repository, every
/// model). Then the cap for the model's kind applies: a rule can lower what a cap allows and never raise it (decision 6 of the GitHub
/// brief). Under Read and write, each class of writes has its own setting (<see cref="GitHubClasses"/>).
/// </summary>
/// <param name="Default">How far every model may reach every repository unless a rule says otherwise.</param>
/// <param name="Rules">The owner's rules, in the order the owner wrote them; the order decides nothing.</param>
/// <param name="DefaultClasses">The default's setting of each class of writes; null for <see cref="GitHubClasses.Defaults"/>.</param>
/// <param name="Caps">The most each kind of model may do anywhere; null for no cap.</param>
/// <param name="Switches">The owner's three switches beside the table (stage 2); null for <see cref="GitHubSwitches.Defaults"/>.</param>
public sealed record GitHubAccessPolicy(GitHubAccess Default, IReadOnlyList<GitHubAccessRule> Rules, GitHubClasses? DefaultClasses = null, GitHubModelCaps? Caps = null, GitHubSwitches? Switches = null)
{
    /// <summary>The switches, <see cref="GitHubSwitches.Defaults"/> when none were set.</summary>
    public GitHubSwitches SwitchesOrDefault => Switches ?? GitHubSwitches.Defaults;

    /// <summary>The most rules a table holds.</summary>
    public const int MaxRules = 200;

    /// <summary>
    /// The table of a product that was never told otherwise, and of a new connection (decision 5): every model may read and write, with
    /// the class defaults, and no cap.
    /// </summary>
    public static GitHubAccessPolicy Initial { get; } = new(GitHubAccess.Write, []);

    /// <summary>The table that refuses everything: what an unreadable file means.</summary>
    public static GitHubAccessPolicy Closed { get; } = new(GitHubAccess.None, [], null, new GitHubModelCaps(GitHubAccess.None, GitHubAccess.None));

    /// <summary>The caps, <see cref="GitHubModelCaps.None"/> when there are none.</summary>
    public GitHubModelCaps CapsOrNone => Caps ?? GitHubModelCaps.None;

    /// <summary>How far <paramref name="model"/> may reach <paramref name="repository"/> (<c>owner/name</c>), after the cap.</summary>
    public GitHubAccess Resolve(string repository, GitHubModel? model) => Grant(repository, model).Access;

    /// <summary>What the table gives <paramref name="model"/> on <paramref name="repository"/> (<c>owner/name</c>): how far, after the cap, and the class settings.</summary>
    public GitHubGrant Grant(string repository, GitHubModel? model)
    {
        ArgumentNullException.ThrowIfNull(repository);
        int exactness = 0;
        GitHubAccess access = Default;
        GitHubClasses classes = DefaultClasses ?? GitHubClasses.Defaults;
        foreach (GitHubAccessRule rule in Rules)
        {
            if (!rule.CoversRepository(repository) || !rule.CoversModel(model))
            {
                continue;
            }

            int own = rule.Exactness;
            if (own > exactness)
            {
                (exactness, access, classes) = (own, rule.Access, rule.ClassSettings);
            }
            else if (own == exactness)
            {
                access = rule.Access < access ? rule.Access : access;
                classes = classes.Stricter(rule.ClassSettings);
            }
        }

        GitHubAccess cap = CapsOrNone.For(model);
        return new GitHubGrant(cap < access ? cap : access, classes);
    }

    /// <summary>
    /// Why the table may not be kept, or null when it may: at most <see cref="MaxRules"/> rules, each naming repositories as <c>*</c>,
    /// <c>owner/*</c> or <c>owner/name</c> and models as <c>*</c>, <c>local</c>, <c>cloud</c> or one model, with no two rules for the
    /// same repositories and models, and every level and setting one of the words.
    /// </summary>
    public string? Refusal()
    {
        if (!Enum.IsDefined(Default) || DefaultClasses is { } classes && !classes.IsValid())
        {
            return "The default access is none, read or write, and each kind of write is allowed, ask or off.";
        }

        if (Caps is { } caps && !(Enum.IsDefined(caps.Local) && Enum.IsDefined(caps.Cloud)))
        {
            return "A cap is none, read or write.";
        }

        if (Rules.Count > MaxRules)
        {
            return $"A table holds at most {MaxRules} rules.";
        }

        var seen = new HashSet<(string, string)>();
        foreach (GitHubAccessRule rule in Rules)
        {
            if (!IsRepositoryPattern(rule.Repository))
            {
                return $"'{rule.Repository}' is not a repository: write owner/name, owner/* for all of one owner's, or * for all.";
            }

            if (!IsModelName(rule.Model))
            {
                return $"'{rule.Model}' is not a model: write a model's name, local, cloud, or * for all.";
            }

            if (!Enum.IsDefined(rule.Access) || rule.Classes is { } own && !own.IsValid())
            {
                return "A rule's access is none, read or write, and each kind of write is allowed, ask or off.";
            }

            if (string.Equals(rule.Repository, GitHubAccessRule.Any, StringComparison.Ordinal) && string.Equals(rule.Model, GitHubAccessRule.Any, StringComparison.Ordinal))
            {
                return "A rule for every repository and every model is the default; set the default instead.";
            }

            if (!seen.Add((rule.Repository.ToUpperInvariant(), rule.Model.ToUpperInvariant())))
            {
                return $"Two rules name {rule.Repository} for {rule.Model}; keep one.";
            }
        }

        return null;
    }

    /// <summary>A repository pattern: <c>*</c>, <c>owner/*</c> or <c>owner/name</c> in the letters GitHub allows.</summary>
    public static bool IsRepositoryPattern(string? pattern)
    {
        if (pattern is null)
        {
            return false;
        }

        if (string.Equals(pattern, GitHubAccessRule.Any, StringComparison.Ordinal))
        {
            return true;
        }

        string[] parts = pattern.Split('/');
        return parts.Length == 2 && IsName(parts[0]) && (string.Equals(parts[1], GitHubAccessRule.Any, StringComparison.Ordinal) || IsName(parts[1]));
    }

    /// <summary>A name GitHub gives an owner or a repository: letters, digits, <c>-</c>, <c>_</c> and <c>.</c>, never <c>.</c> or <c>..</c> alone.</summary>
    public static bool IsName(string name) =>
        name.Length is > 0 and <= 100 && name is not ("." or "..") && name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool IsModelName(string? model) =>
        model is { Length: > 0 and <= 128 } && model.All(static c => c is > ' ' and <= '~');
}
