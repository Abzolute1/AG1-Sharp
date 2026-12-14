using Ag1.Domain.GitHub;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// The owner's GitHub access table (2026-12-03): the rule that names a request most exactly decides it, and of two equally exact the
/// stricter wins; a table that cannot be kept says why. A change of the resolution is a change of this table.
/// </summary>
public sealed class GitHubAccessTests
{
    private static readonly GitHubModel Opus = new("anthropic", "claude-opus-5-5", Local: false);
    private static readonly GitHubModel Qwen = new("local", "qwen3.6-35b-a3b", Local: true);
    private static readonly GitHubModel Grok = new("xai", "grok-5", Local: false);

    /// <summary>The rules, written repository|model|access and separated by ';'.</summary>
    private const string Owners =
        "octo/secret|*|none;"
        + "octo/*|*|read;"
        + "*|claude-opus-5-5|read;"
        + "*|local|none;"
        + "octo/tools|local|read;"
        + "octo/tools|anthropic|write;"
        + "acme/*|cloud|write;"
        + "acme/site|*|read";

    /// <summary>Default, rules, repository, model, then the access expected.</summary>
    public static TheoryData<string, string, string, string, string> Table => new()
    {
        // Nothing but the default.
        { "write", string.Empty, "octo/hello", "opus", "write" },
        { "read", string.Empty, "octo/hello", "qwen", "read" },
        { "none", string.Empty, "octo/hello", "unknown", "none" },

        // A repository rule is more exact than the default; an owner's is less exact than one repository's.
        { "write", Owners, "octo/secret", "grok", "none" },
        { "write", Owners, "octo/hello", "grok", "read" },
        { "write", Owners, "OCTO/Hello", "grok", "read" },
        { "write", Owners, "other/repo", "grok", "write" },

        // A model named outright: as exact as one repository, so the stricter of the two wins.
        { "write", Owners, "octo/secret", "opus", "none" },
        { "write", Owners, "other/repo", "opus", "read" },

        // A named model (2) beats an owner's rule (1); tied with a repository rule (2) the stricter wins.
        { "write", Owners, "octo/hello", "opus", "read" },

        // Local models: the class (1) is less exact than one repository (2), equal to an owner's (1).
        { "write", Owners, "other/repo", "qwen", "none" },
        { "write", Owners, "octo/hello", "qwen", "none" },
        { "write", Owners, "octo/tools", "qwen", "read" },

        // A rule naming both a repository and a model (3 or 4) beats every rule that names one of them.
        { "write", Owners, "octo/tools", "opus", "write" },
        { "write", Owners, "acme/repo", "grok", "write" },
        { "write", Owners, "acme/repo", "opus", "read" },

        // A cloud rule on an owner (2) ties with a repository rule (2): the stricter wins.
        { "write", Owners, "acme/site", "grok", "read" },

        // A session whose model is not known is named only by rules for every model.
        { "write", Owners, "other/repo", "unknown", "write" },
        { "write", Owners, "octo/hello", "unknown", "read" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void The_most_exact_rule_decides_and_the_stricter_of_two_equally_exact(string defaultAccess, string rules, string repository, string model, string expected)
    {
        var policy = new GitHubAccessPolicy(Parse(defaultAccess), Rules(rules));

        GitHubAccess resolved = policy.Resolve(repository, Model(model));

        Assert.Null(policy.Refusal());
        Assert.Equal(Parse(expected), resolved);
    }

    [Theory]
    [InlineData("octo|*|read", "'octo' is not a repository")]
    [InlineData("octo/*/x|*|read", "is not a repository")]
    [InlineData("octo/..|*|read", "is not a repository")]
    [InlineData("octo/a|two words|read", "is not a model")]
    [InlineData("*|*|read", "set the default instead")]
    [InlineData("octo/a|*|read;OCTO/A|*|none", "Two rules name")]
    public void A_table_that_cannot_be_kept_says_why(string rules, string why)
    {
        Assert.Contains(why, new GitHubAccessPolicy(GitHubAccess.Read, Rules(rules)).Refusal(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_model_is_told_plainly_that_the_users_settings_decided_and_not_to_work_around_them()
    {
        // Changed on 2026-12-03: RefusalText(repository, access, write) became GitHubWords.Refused(repository, access, class), which also
        // names a class that is off, and every refusal now says where the user changes it.
        string blocked = GitHubWords.Refused("octo/secret", GitHubAccess.None, GitHubActionClass.Read);
        string readOnly = GitHubWords.Refused("octo/hello", GitHubAccess.Read, GitHubActionClass.Comment);
        string off = GitHubWords.Refused("octo/hello", GitHubAccess.Write, GitHubActionClass.Merge);

        Assert.Contains("The user's GitHub settings do not let this model use octo/secret", blocked, StringComparison.Ordinal);
        Assert.Contains("Do not try to reach it another way", blocked, StringComparison.Ordinal);
        Assert.Contains("let this model read octo/hello but not write to it", readOnly, StringComparison.Ordinal);
        Assert.Contains("Do not try to write to it another way", readOnly, StringComparison.Ordinal);
        Assert.Contains("do not let this model merge and close pull requests in octo/hello", off, StringComparison.Ordinal);
        Assert.Contains("Do not try to do it another way", off, StringComparison.Ordinal);
        Assert.All([blocked, readOnly, off], static sentence =>
        {
            Assert.Contains("nothing was sent", sentence, StringComparison.Ordinal);
            Assert.Contains("The user can", sentence, StringComparison.Ordinal);
            Assert.Contains(GitHubWords.Where, sentence, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_product_never_told_otherwise_keeps_what_it_did_before_the_table()
    {
        Assert.Equal(GitHubAccess.Write, GitHubAccessPolicy.Initial.Resolve("octo/hello", Opus));
    }

    private static GitHubModel? Model(string name) => name switch
    {
        "opus" => Opus,
        "qwen" => Qwen,
        "grok" => Grok,
        _ => null,
    };

    private static GitHubAccess Parse(string access) => Enum.Parse<GitHubAccess>(access, ignoreCase: true);

    private static List<GitHubAccessRule> Rules(string rules) =>
        [.. rules.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static row => row.Split('|')).Select(static parts => new GitHubAccessRule(parts[0], parts[1], Parse(parts[2])))];
}
