using Ag1.Domain.GitHub;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The caps of the GitHub table (decision 6 of the GitHub brief of 2026-12-03): "never more than this", for the models on this PC and for
/// cloud models. A rule, however exactly it names a repository or a model, lowers what a cap allows and never raises it; of two equally
/// exact rules the stricter decides, class by class; a session whose model is not known gets the stricter of the two caps.
/// </summary>
public sealed class GitHubCapTests
{
    private const string Repository = "acme/site";

    private static readonly GitHubModel Local = new("local", "qwen3.6-35b-a3b", Local: true);
    private static readonly GitHubModel Cloud = new("anthropic", "claude-opus-5-5", Local: false);
    private static readonly GitHubAccess[] Levels = [GitHubAccess.None, GitHubAccess.Read, GitHubAccess.Write];
    private static readonly GitHubModel?[] Models = [Local, Cloud, null];

    /// <summary>A rule's repositories and models, and which of the three models (local, cloud, not known) it names.</summary>
    public static TheoryData<string, string, string> Rules => new()
    {
        { "acme/site", "*", "local cloud unknown" },
        { "ACME/SITE", "*", "local cloud unknown" },
        { "acme/*", "*", "local cloud unknown" },
        { "*", "local", "local" },
        { "*", "cloud", "cloud" },
        { "*", "qwen3.6-35b-a3b", "local" },
        { "*", "anthropic", "cloud" },
        { "acme/*", "local", "local" },
        { "acme/site", "cloud", "cloud" },
        { "acme/site", "claude-opus-5-5", "cloud" },
        { "other/site", "*", string.Empty },
        { "other/*", "local", string.Empty },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void A_rule_lowers_what_a_cap_allows_and_never_raises_it(string repositories, string models, string names)
    {
        var failures = new List<string>();
        foreach (GitHubAccess fallback in Levels)
        {
            foreach (GitHubAccess ruled in Levels)
            {
                foreach (GitHubAccess capLocal in Levels)
                {
                    foreach (GitHubAccess capCloud in Levels)
                    {
                        var caps = new GitHubModelCaps(capLocal, capCloud);
                        var policy = new GitHubAccessPolicy(fallback, [new GitHubAccessRule(repositories, models, ruled)], null, caps);
                        Assert.Null(policy.Refusal());
                        foreach (GitHubModel? model in Models)
                        {
                            string kind = model is null ? "unknown" : model.Local ? "local" : "cloud";
                            GitHubAccess cap = model is null ? Min(capLocal, capCloud) : model.Local ? capLocal : capCloud;
                            GitHubAccess named = names.Split(' ').Contains(kind, StringComparer.Ordinal) ? ruled : fallback;
                            GitHubAccess expected = Min(cap, named);
                            GitHubAccess resolved = policy.Resolve(Repository, model);
                            if (resolved != expected || resolved > cap || caps.For(model) != cap)
                            {
                                failures.Add($"default {fallback}, {repositories}|{models} {ruled}, caps {capLocal}/{capCloud}, {kind}: {resolved}, expected {expected}");
                            }
                        }
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    [Fact]
    public void The_most_exact_rule_lowers_below_a_cap_but_never_lifts_above_one()
    {
        var caps = new GitHubModelCaps(Local: GitHubAccess.Read, Cloud: GitHubAccess.Write);
        var lower = new GitHubAccessPolicy(GitHubAccess.Write, [new GitHubAccessRule(Repository, "qwen3.6-35b-a3b", GitHubAccess.None)], null, caps);
        var lift = new GitHubAccessPolicy(GitHubAccess.Write, [new GitHubAccessRule(Repository, "qwen3.6-35b-a3b", GitHubAccess.Write)], null, caps);

        Assert.Equal(GitHubAccess.None, lower.Resolve(Repository, Local));
        Assert.Equal(GitHubAccess.Read, lift.Resolve(Repository, Local));
        Assert.Equal(GitHubAccess.Write, lift.Resolve(Repository, Cloud));
        Assert.Equal(GitHubClassSetting.Allowed, lift.Grant(Repository, Local).Of(GitHubActionClass.Read));
        Assert.All(GitHubClasses.Writes, actionClass => Assert.Equal(GitHubClassSetting.Off, lift.Grant(Repository, Local).Of(actionClass)));
    }

    [Theory]
    [InlineData("None", "Write", "None")]
    [InlineData("Write", "None", "None")]
    [InlineData("Read", "Write", "Read")]
    [InlineData("Write", "Read", "Read")]
    [InlineData("Write", "Write", "Write")]
    public void A_session_whose_model_is_not_known_gets_the_stricter_of_the_two_caps(string local, string cloud, string expected)
    {
        var caps = new GitHubModelCaps(Enum.Parse<GitHubAccess>(local), Enum.Parse<GitHubAccess>(cloud));

        Assert.Equal(Enum.Parse<GitHubAccess>(expected), caps.For(null));
        Assert.Equal(Enum.Parse<GitHubAccess>(expected), new GitHubAccessPolicy(GitHubAccess.Write, [], null, caps).Resolve(Repository, null));
    }

    [Fact]
    public void Of_two_equally_exact_rules_the_stricter_decides_class_by_class_and_then_the_cap()
    {
        GitHubClasses first = GitHubClasses.Defaults with { Merge = GitHubClassSetting.Allowed, Push = GitHubClassSetting.Off, Comment = GitHubClassSetting.Ask };
        GitHubClasses second = GitHubClasses.Defaults with { Merge = GitHubClassSetting.Off, Push = GitHubClassSetting.Allowed, Workflows = GitHubClassSetting.Allowed };
        GitHubAccessRule byRepository = new(Repository, "*", GitHubAccess.Write, first);
        GitHubAccessRule byModel = new("*", "claude-opus-5-5", GitHubAccess.Read, second);
        var policy = new GitHubAccessPolicy(GitHubAccess.Write, [byRepository, byModel]);
        var reversed = policy with { Rules = [byModel, byRepository] };

        GitHubGrant grant = policy.Grant(Repository, Cloud);

        Assert.Equal(byRepository.Exactness, byModel.Exactness);
        Assert.Equal(GitHubAccess.Read, grant.Access);
        Assert.Equal(grant, reversed.Grant(Repository, Cloud));
        Assert.Equal(GitHubClassSetting.Off, grant.Classes.Merge);
        Assert.Equal(GitHubClassSetting.Off, grant.Classes.Push);
        Assert.Equal(GitHubClassSetting.Ask, grant.Classes.Comment);
        Assert.Equal(GitHubClassSetting.Ask, grant.Classes.Workflows);
        Assert.Equal(GitHubClasses.Defaults.PullRequest, grant.Classes.PullRequest);

        // Both rules at write: the classes still meet at the stricter, and a cap of read leaves only the read.
        var bothWrite = policy with { Rules = [byRepository, byModel with { Access = GitHubAccess.Write }] };
        Assert.Equal(GitHubAccess.Write, bothWrite.Resolve(Repository, Cloud));
        Assert.Equal(GitHubClassSetting.Off, bothWrite.Grant(Repository, Cloud).Of(GitHubActionClass.Merge));
        Assert.Equal(GitHubClassSetting.Allowed, bothWrite.Grant(Repository, Cloud).Of(GitHubActionClass.PullRequest));
        var capped = bothWrite with { Caps = new GitHubModelCaps(GitHubAccess.Write, GitHubAccess.Read) };
        Assert.Equal(GitHubClassSetting.Off, capped.Grant(Repository, Cloud).Of(GitHubActionClass.PullRequest));
        Assert.Equal(GitHubClassSetting.Allowed, capped.Grant(Repository, Cloud).Of(GitHubActionClass.Read));
    }

    [Fact]
    public void A_more_exact_rule_brings_its_own_classes_and_a_rule_without_classes_brings_the_defaults()
    {
        GitHubClasses loose = GitHubClasses.Defaults with { Merge = GitHubClassSetting.Allowed, PushDefault = GitHubClassSetting.Ask };
        var policy = new GitHubAccessPolicy(GitHubAccess.Write, [new GitHubAccessRule(Repository, "*", GitHubAccess.Write, loose), new GitHubAccessRule("acme/*", "*", GitHubAccess.Write)], DefaultClasses: loose with { Comment = GitHubClassSetting.Off });

        Assert.Equal(loose, policy.Grant(Repository, Cloud).Classes);
        Assert.Equal(GitHubClasses.Defaults, policy.Grant("acme/other", Cloud).Classes);
        Assert.Equal(loose with { Comment = GitHubClassSetting.Off }, policy.Grant("else/where", Cloud).Classes);
    }

    [Fact]
    public void A_new_connection_lets_every_model_write_with_the_defaults_and_an_unreadable_table_refuses_everything()
    {
        GitHubGrant initial = GitHubAccessPolicy.Initial.Grant(Repository, null);
        GitHubGrant closed = GitHubAccessPolicy.Closed.Grant(Repository, Local);

        Assert.Equal(new GitHubGrant(GitHubAccess.Write, GitHubClasses.Defaults), initial);
        Assert.Equal(GitHubModelCaps.None, GitHubAccessPolicy.Initial.CapsOrNone);
        Assert.Equal(GitHubAccess.None, closed.Access);
        Assert.Equal(GitHubClassSetting.Off, closed.Of(GitHubActionClass.Read));
        Assert.Equal(GitHubAccess.None, (GitHubAccessPolicy.Closed with { Default = GitHubAccess.Write }).Resolve(Repository, Cloud));
        Assert.Null(GitHubAccessPolicy.Initial.Refusal());
        Assert.Null(GitHubAccessPolicy.Closed.Refusal());
    }

    [Fact]
    public void A_table_with_a_level_or_setting_that_names_nothing_says_why()
    {
        var bad = (GitHubClassSetting)7;
        GitHubAccessPolicy table = GitHubAccessPolicy.Initial;

        Assert.Equal("A cap is none, read or write.", (table with { Caps = new GitHubModelCaps((GitHubAccess)9, GitHubAccess.Read) }).Refusal());
        Assert.Equal("The default access is none, read or write, and each kind of write is allowed, ask or off.", (table with { DefaultClasses = GitHubClasses.Defaults with { Merge = bad } }).Refusal());
        Assert.Equal("The default access is none, read or write, and each kind of write is allowed, ask or off.", (table with { Default = (GitHubAccess)5 }).Refusal());
        Assert.Equal(
            "A rule's access is none, read or write, and each kind of write is allowed, ask or off.",
            (table with { Rules = [new GitHubAccessRule(Repository, "*", GitHubAccess.Write, GitHubClasses.Defaults with { ForcePush = bad })] }).Refusal());
        Assert.Equal("A table holds at most 200 rules.", (table with { Rules = [.. Enumerable.Range(0, 201).Select(static n => new GitHubAccessRule($"acme/r{n}", "*", GitHubAccess.Read))] }).Refusal());
    }

    private static GitHubAccess Min(GitHubAccess one, GitHubAccess other) => one < other ? one : other;
}
