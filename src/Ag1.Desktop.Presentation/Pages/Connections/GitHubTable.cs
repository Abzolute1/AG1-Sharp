using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The owner's GitHub access table as Settings → GitHub reads and changes it (2026-12-03): the choices of each menu in words, what a row
/// shows, each change as the whole new table (<c>github.access.set</c> replaces it), and what a repository's settings mean in sentences.
/// What a model may do is always the Domain's answer (<see cref="GitHubAccessPolicy.Grant"/>, <see cref="GitHubWords.Summary"/>); nothing
/// here decides it again.
/// </summary>
public static class GitHubTable
{
    /// <summary>The first choice of a repository's menu: no rule of its own.</summary>
    public const string UseDefault = "Use the default";

    /// <summary>The level words, in the order the menus offer them.</summary>
    public static IReadOnlyList<string> Levels { get; } = ["none", "read", "write"];

    /// <summary>The levels in words: "Blocked", "Read only", "Read and write".</summary>
    public static IReadOnlyList<string> LevelWords { get; } = [.. Levels.Select(static level => GitHubWords.Level(GitHubAccessBodies.Access(level)))];

    /// <summary>A repository's menu: "Use the default", then the three levels.</summary>
    public static IReadOnlyList<string> RepositoryWords { get; } = [UseDefault, .. LevelWords];

    /// <summary>The cap words, in the order the cap menus offer them: no cap first.</summary>
    public static IReadOnlyList<string> Caps { get; } = ["write", "read", "none"];

    /// <summary>The cap menus in words.</summary>
    public static IReadOnlyList<string> CapWords { get; } = ["No limit", "Read only", "Blocked"];

    /// <summary>The settings of a kind of write, in the order the menus offer them.</summary>
    public static IReadOnlyList<GitHubClassSetting> Settings { get; } = [GitHubClassSetting.Allowed, GitHubClassSetting.Ask, GitHubClassSetting.Off];

    /// <summary>The settings in words: "Allowed", "Ask first", "Off".</summary>
    public static IReadOnlyList<string> SettingWords { get; } = [.. Settings.Select(GitHubWords.Setting)];

    /// <summary>Where <paramref name="level"/> is among <see cref="Levels"/>; Blocked for a word that names none.</summary>
    public static int LevelIndex(string? level) => Math.Max(0, Index(Levels, level));

    /// <summary>Where the repository's own level is in its menu: 0 for "Use the default".</summary>
    public static int RepositoryIndex(GitHubAccessBody table, string repository) => RuleOf(table, repository) is { } rule ? LevelIndex(rule.Access) + 1 : 0;

    /// <summary>Where the cap of the models on this PC (<paramref name="local"/>) or the cloud models is in its menu.</summary>
    public static int CapIndex(GitHubAccessBody table, bool local)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Math.Max(0, Index(Caps, table.Caps is { } caps ? local ? caps.Local : caps.Cloud : "write"));
    }

    /// <summary>The rule that names <paramref name="repository"/> for <paramref name="model"/> exactly; null when none does.</summary>
    public static GitHubAccessRuleBody? RuleOf(GitHubAccessBody table, string repository, string model = GitHubAccessRule.Any)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.Rules.FirstOrDefault(rule => Names(rule, repository, model));
    }

    /// <summary>Whether a rule names <paramref name="repository"/> exactly, for every model or for some.</summary>
    public static bool HasRule(GitHubAccessBody table, string repository)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.Rules.Any(rule => string.Equals(rule.Repository, repository, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The rules for one model or one kind of model on <paramref name="repository"/>, in the order they were written.</summary>
    public static IReadOnlyList<GitHubAccessRuleBody> Exceptions(GitHubAccessBody table, string repository)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. table.Rules.Where(rule => string.Equals(rule.Repository, repository, StringComparison.OrdinalIgnoreCase) && !string.Equals(rule.Model, GitHubAccessRule.Any, StringComparison.Ordinal))];
    }

    /// <summary>The owners' patterns the rules name (<c>acme/*</c>), each once, in the order first written.</summary>
    public static IReadOnlyList<string> Patterns(GitHubAccessBody table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. table.Rules.Select(static rule => rule.Repository).Where(static repository => repository.EndsWith("/*", StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The class settings the default's rows show.</summary>
    public static GitHubClasses DefaultClasses(GitHubAccessBody table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return GitHubAccessBodies.ClassesOf(table.DefaultClasses) ?? GitHubClasses.Defaults;
    }

    /// <summary>
    /// The class settings a repository's rows show for <paramref name="model"/> (<c>*</c> for every model): its rule's, or what the
    /// table gives there without a rule of its own.
    /// </summary>
    public static GitHubClasses ClassesOf(GitHubAccessBody table, string repository, string model = GitHubAccessRule.Any) =>
        RuleOf(table, repository, model) is { } rule ? GitHubAccessBodies.ClassesOf(rule.Classes) ?? GitHubClasses.Defaults : Uncapped(table).Grant(repository, null).Classes;

    /// <summary>Whether the kinds of write mean anything on <paramref name="repository"/> for every model: it is Read and write before any cap.</summary>
    public static bool Writes(GitHubAccessBody table, string repository) => string.Equals(EveryLevel(table, repository), "write", StringComparison.Ordinal);

    /// <summary>The level every model has on <paramref name="repository"/> before any cap: its rule's, else the default's.</summary>
    public static string EveryLevel(GitHubAccessBody table, string repository)
    {
        ArgumentNullException.ThrowIfNull(table);
        return GitHubAccessBodies.Word(Uncapped(table).Grant(repository, null).Access);
    }

    /// <summary>The table with the default at <paramref name="level"/>.</summary>
    public static GitHubAccessBody WithDefault(GitHubAccessBody table, string level)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Clean(table) with { Default = Known(level) };
    }

    /// <summary>The table with the default's <paramref name="actionClass"/> at <paramref name="setting"/>.</summary>
    public static GitHubAccessBody WithDefaultClass(GitHubAccessBody table, GitHubActionClass actionClass, GitHubClassSetting setting) =>
        Clean(table) with { DefaultClasses = GitHubAccessBodies.WordsOf(DefaultClasses(table).With(actionClass, setting)) };

    /// <summary>The table with the cap of the models on this PC (<paramref name="local"/>) or the cloud models at <paramref name="level"/>; no caps at all when neither caps.</summary>
    public static GitHubAccessBody WithCap(GitHubAccessBody table, bool local, string level)
    {
        ArgumentNullException.ThrowIfNull(table);
        GitHubCapsBody caps = table.Caps ?? new GitHubCapsBody("write", "write");
        caps = local ? caps with { Local = Known(level) } : caps with { Cloud = Known(level) };
        return Clean(table) with { Caps = caps is { Local: "write", Cloud: "write" } ? null : caps };
    }

    /// <summary>
    /// The table with <paramref name="repository"/>'s level for <paramref name="model"/> at <paramref name="level"/>, or without its rule when
    /// null. A rule kept keeps its kinds of write; a new exception under Read and write starts from what every model has there.
    /// </summary>
    public static GitHubAccessBody WithLevel(GitHubAccessBody table, string repository, string? level, string model = GitHubAccessRule.Any)
    {
        ArgumentNullException.ThrowIfNull(table);
        GitHubAccessRuleBody? kept = RuleOf(table, repository, model);
        if (level is null)
        {
            return Clean(table) with { Rules = [.. table.Rules.Where(rule => !Names(rule, repository, model))] };
        }

        IReadOnlyDictionary<string, string>? classes = kept?.Classes;
        if (kept is null && !string.Equals(model, GitHubAccessRule.Any, StringComparison.Ordinal) && ClassesOf(table, repository) is { } every && every != GitHubClasses.Defaults)
        {
            classes = GitHubAccessBodies.WordsOf(every);
        }

        return Put(table, new GitHubAccessRuleBody(kept?.Repository ?? repository, kept?.Model ?? model, Known(level), classes));
    }

    /// <summary>
    /// The table with <paramref name="repository"/>'s <paramref name="actionClass"/> for <paramref name="model"/> at <paramref name="setting"/>.
    /// A repository without a rule gets one at the level every model has there now, so nothing else changes.
    /// </summary>
    public static GitHubAccessBody WithClass(GitHubAccessBody table, string repository, GitHubActionClass actionClass, GitHubClassSetting setting, string model = GitHubAccessRule.Any)
    {
        ArgumentNullException.ThrowIfNull(table);
        GitHubAccessRuleBody? kept = RuleOf(table, repository, model);
        string access = kept?.Access ?? GitHubAccessBodies.Word(Uncapped(table).Grant(repository, null).Access);
        IReadOnlyDictionary<string, string>? classes = GitHubAccessBodies.WordsOf(ClassesOf(table, repository, model).With(actionClass, setting));
        return Put(table, new GitHubAccessRuleBody(kept?.Repository ?? repository, kept?.Model ?? model, access, classes));
    }

    /// <summary>The owner's three switches as the page shows them: the table's, else the product's defaults.</summary>
    public static GitHubSwitchesBody SwitchesOf(GitHubAccessBody table)
    {
        ArgumentNullException.ThrowIfNull(table);
        GitHubSwitches defaults = GitHubSwitches.Defaults;
        return table.Switches ?? new GitHubSwitchesBody(defaults.AskAfterOutside, defaults.CoAuthor, defaults.FullRightsSignIn);
    }

    /// <summary>The table with the switch <paramref name="which"/> (<c>askAfterOutside</c>, <c>coAuthor</c> or <c>fullRightsSignIn</c>) on or off.</summary>
    public static GitHubAccessBody WithSwitch(GitHubAccessBody table, string which, bool on)
    {
        GitHubSwitchesBody switches = SwitchesOf(table);
        return Clean(table) with
        {
            Switches = which switch
            {
                "askAfterOutside" => switches with { AskAfterOutside = on },
                "coAuthor" => switches with { CoAuthor = on },
                "fullRightsSignIn" => switches with { FullRightsSignIn = on },
                _ => throw new ArgumentOutOfRangeException(nameof(which), which, "Not a GitHub switch."),
            },
        };
    }

    /// <summary>
    /// What <paramref name="repository"/>'s settings mean, in sentences: every model's, then the models on this PC's and the cloud models'
    /// when a cap or a rule of theirs gives them less or other.
    /// </summary>
    public static IReadOnlyList<string> Summary(GitHubAccessBody table, string repository)
    {
        ArgumentNullException.ThrowIfNull(table);
        GitHubAccessPolicy policy = GitHubAccessBodies.PolicyOf(table);
        string shown = Shown(repository);
        GitHubGrant every = Uncapped(table).Grant(repository, null);
        var lines = new List<string> { GitHubWords.Summary("Every model", shown, every) };
        foreach (GitHubModelChoice kind in new[] { GitHubModelChoice.OnThisPc, GitHubModelChoice.Cloud })
        {
            string own = GitHubWords.Summary(kind.Name, shown, policy.Grant(repository, kind.Model));
            if (!string.Equals(own, GitHubWords.Summary(kind.Name, shown, every), StringComparison.Ordinal))
            {
                lines.Add(own);
            }
        }

        return lines;
    }

    /// <summary>What <paramref name="choice"/> may do on <paramref name="repository"/>, in sentences, after its cap when its kind is known.</summary>
    public static string SummaryOf(GitHubAccessBody table, string repository, GitHubModelChoice choice)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(choice);
        GitHubAccessPolicy policy = choice.Known ? GitHubAccessBodies.PolicyOf(table) : Uncapped(table);
        return GitHubWords.Summary(choice.Name, Shown(repository), policy.Grant(repository, choice.Model));
    }

    /// <summary>Why <paramref name="pattern"/> names no owner and no repository a rule can name; null when it names one.</summary>
    public static string? PatternProblem(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        const string How = "Write an owner and a star, such as acme/*, or one repository, such as acme/site.";
        return GitHubAccessPolicy.IsRepositoryPattern(pattern) && !string.Equals(pattern, GitHubAccessRule.Any, StringComparison.Ordinal)
            ? null
            : pattern.Length == 0 ? How : $"'{pattern}' is not an owner or a repository. " + How;
    }

    /// <summary>"Show 30 more": the next page's size; empty when every repository that matches is shown.</summary>
    public static string More(GitHubReposBody? page, int shown) => page is not null && page.Total > shown && page.Page < page.Pages
        ? "Show " + Math.Min(page.Total - shown, page.Repositories.Count > 0 ? page.Repositories.Count : 30).ToString(CultureInfo.InvariantCulture) + " more"
        : string.Empty;

    /// <summary>"Showing 30 of 412 repositories."; empty before a page.</summary>
    public static string Shown(GitHubReposBody? page, int shown) => page is { Total: > 0 }
        ? "Showing " + shown.ToString(CultureInfo.InvariantCulture) + " of " + page.Total.ToString(CultureInfo.InvariantCulture) + (page.Total == 1 ? " repository." : " repositories.")
        : string.Empty;

    /// <summary>A repository as a sentence names it: <c>acme/site</c>, or "every repository of acme" for <c>acme/*</c>.</summary>
    public static string Shown(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return repository.EndsWith("/*", StringComparison.Ordinal) ? "every repository of " + repository[..^2] : repository;
    }

    private static GitHubAccessPolicy Uncapped(GitHubAccessBody table) => GitHubAccessBodies.PolicyOf(table with { Caps = null });

    private static GitHubAccessBody Put(GitHubAccessBody table, GitHubAccessRuleBody rule)
    {
        bool replaced = false;
        var rules = new List<GitHubAccessRuleBody>(table.Rules.Count + 1);
        foreach (GitHubAccessRuleBody old in table.Rules)
        {
            if (Names(old, rule.Repository, rule.Model))
            {
                rules.Add(rule);
                replaced = true;
            }
            else
            {
                rules.Add(old);
            }
        }

        if (!replaced)
        {
            rules.Add(rule);
        }

        return Clean(table) with { Rules = rules };
    }

    private static GitHubAccessBody Clean(GitHubAccessBody table) => table with { Explanation = null };

    private static bool Names(GitHubAccessRuleBody rule, string repository, string model) =>
        string.Equals(rule.Repository, repository, StringComparison.OrdinalIgnoreCase) && string.Equals(rule.Model, model, StringComparison.OrdinalIgnoreCase);

    private static string Known(string level) => GitHubAccessBodies.Word(GitHubAccessBodies.Access(level));

    private static int Index(IReadOnlyList<string> words, string? word)
    {
        for (int index = 0; index < words.Count; index++)
        {
            if (string.Equals(words[index], word, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
}
