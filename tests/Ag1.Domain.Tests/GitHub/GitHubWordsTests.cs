using Ag1.Domain.GitHub;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The words of the GitHub table (2026-12-03): what a grant means in sentences a person reads (<see cref="GitHubWords.Summary"/>), and
/// the class and setting words a file and a method use (<see cref="GitHubClasses"/>), which must read back to what they name.
/// </summary>
public sealed class GitHubWordsTests
{
    private const string Repository = "acme/site";

    private static readonly GitHubClasses AllAllowed = Uniform(GitHubClassSetting.Allowed);

    [Fact]
    public void The_defaults_read_as_three_sentences()
    {
        Assert.Equal(
            "Every model may read acme/site, comment, open pull requests and push to its own branches. It asks first to merge or re-run workflows. It may not push to the default branch or force push.",
            GitHubWords.Summary("Every model", Repository, new GitHubGrant(GitHubAccess.Write, GitHubClasses.Defaults)));
    }

    [Theory]
    [InlineData("None", "allowed", "Qwen may not use acme/site.")]
    [InlineData("Read", "allowed", "Qwen may read acme/site, but not write to it.")]
    [InlineData("Write", "off", "Qwen may read acme/site, but not write to it.")]
    [InlineData("Write", "allowed", "Qwen may read acme/site, comment, open pull requests, push to its own branches, merge, re-run workflows, push to the default branch and force push.")]
    [InlineData("Write", "ask", "Qwen may read acme/site. It asks first to comment, open pull requests, push to its own branches, merge, re-run workflows, push to the default branch or force push.")]
    public void A_grant_reads_as_what_the_model_may_do(string access, string setting, string expected)
    {
        var grant = new GitHubGrant(Enum.Parse<GitHubAccess>(access), Uniform(GitHubClasses.SettingOf(setting)!.Value));

        Assert.Equal(expected, GitHubWords.Summary("Qwen", Repository, grant));
    }

    [Fact]
    public void One_class_of_each_kind_reads_without_a_list()
    {
        GitHubClasses classes = Uniform(GitHubClassSetting.Off) with { Comment = GitHubClassSetting.Allowed, Merge = GitHubClassSetting.Ask };
        GitHubClasses asksOnly = Uniform(GitHubClassSetting.Off) with { Workflows = GitHubClassSetting.Ask };

        Assert.Equal(
            "Qwen may read acme/site and comment. It asks first to merge. It may not open pull requests, push to its own branches, re-run workflows, push to the default branch or force push.",
            GitHubWords.Summary("Qwen", Repository, new GitHubGrant(GitHubAccess.Write, classes)));
        Assert.Equal(
            "Qwen may read acme/site. It asks first to re-run workflows. It may not comment, open pull requests, push to its own branches, merge, push to the default branch or force push.",
            GitHubWords.Summary("Qwen", Repository, new GitHubGrant(GitHubAccess.Write, asksOnly)));
    }

    [Fact]
    public void Every_class_has_a_key_that_reads_back_to_it_whatever_its_case()
    {
        GitHubActionClass[] all = Enum.GetValues<GitHubActionClass>();
        string[] keys = [.. all.Select(GitHubClasses.Key)];

        Assert.Equal(["read", "comment", "pullRequest", "push", "merge", "workflows", "pushDefault", "forcePush"], keys);
        Assert.All(all, static actionClass =>
        {
            Assert.Equal(actionClass, GitHubClasses.ClassOf(GitHubClasses.Key(actionClass)));
            Assert.Equal(actionClass, GitHubClasses.ClassOf(GitHubClasses.Key(actionClass).ToUpperInvariant()));
        });
        Assert.Equal(all.Skip(1), GitHubClasses.Writes);
        Assert.Null(GitHubClasses.ClassOf(null));
        Assert.Null(GitHubClasses.ClassOf("pull_request"));
        Assert.Null(GitHubClasses.ClassOf(string.Empty));
    }

    [Fact]
    public void Every_setting_has_a_word_that_reads_back_to_it_whatever_its_case()
    {
        GitHubClassSetting[] all = Enum.GetValues<GitHubClassSetting>();

        Assert.Equal(["off", "ask", "allowed"], all.Select(GitHubClasses.Word), StringComparer.Ordinal);
        Assert.All(all, static setting =>
        {
            Assert.Equal(setting, GitHubClasses.SettingOf(GitHubClasses.Word(setting)));
            Assert.Equal(setting, GitHubClasses.SettingOf(GitHubClasses.Word(setting).ToUpperInvariant()));
        });
        Assert.Null(GitHubClasses.SettingOf(null));
        Assert.Null(GitHubClasses.SettingOf("ask first"));
        Assert.Null(GitHubClasses.SettingOf("yes"));
    }

    [Fact]
    public void Each_class_is_read_and_set_on_its_own_and_a_read_has_no_setting()
    {
        foreach (GitHubActionClass actionClass in GitHubClasses.Writes)
        {
            GitHubClasses one = Uniform(GitHubClassSetting.Allowed).With(actionClass, GitHubClassSetting.Off);
            Assert.All(GitHubClasses.Writes, other => Assert.Equal(other == actionClass ? GitHubClassSetting.Off : GitHubClassSetting.Allowed, one.Of(other)));
        }

        Assert.Equal(GitHubClassSetting.Allowed, Uniform(GitHubClassSetting.Off).Of(GitHubActionClass.Read));
        Assert.Equal(GitHubClasses.Defaults, GitHubClasses.Defaults.With(GitHubActionClass.Read, GitHubClassSetting.Off));
    }

    [Fact]
    public void The_stricter_of_two_is_taken_class_by_class_in_either_order()
    {
        GitHubClasses one = AllAllowed with { Comment = GitHubClassSetting.Off, Merge = GitHubClassSetting.Ask };
        GitHubClasses other = AllAllowed with { Comment = GitHubClassSetting.Ask, Push = GitHubClassSetting.Off, PushDefault = GitHubClassSetting.Ask };
        GitHubClasses expected = AllAllowed with { Comment = GitHubClassSetting.Off, Merge = GitHubClassSetting.Ask, Push = GitHubClassSetting.Off, PushDefault = GitHubClassSetting.Ask };

        Assert.Equal(expected, one.Stricter(other));
        Assert.Equal(expected, other.Stricter(one));
        Assert.Equal(one, one.Stricter(one));
        Assert.Equal(one, one.Stricter(AllAllowed));
        Assert.Equal(Uniform(GitHubClassSetting.Off), one.Stricter(Uniform(GitHubClassSetting.Off)));
    }

    [Fact]
    public void Settings_are_valid_only_when_each_is_one_of_the_three()
    {
        Assert.True(GitHubClasses.Defaults.IsValid());
        Assert.True(Uniform(GitHubClassSetting.Off).IsValid());
        Assert.All(GitHubClasses.Writes, static actionClass => Assert.False(GitHubClasses.Defaults.With(actionClass, (GitHubClassSetting)3).IsValid()));
        Assert.False(GitHubClasses.Defaults.With(GitHubActionClass.Merge, (GitHubClassSetting)(-1)).IsValid());
    }

    [Fact]
    public void Every_class_setting_and_level_has_its_own_plain_words()
    {
        GitHubActionClass[] all = Enum.GetValues<GitHubActionClass>();

        Assert.Equal(all.Length, all.Select(GitHubWords.Label).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Length, all.Select(GitHubWords.Verb).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Length, all.Select(GitHubWords.Brief).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["Off", "Ask first", "Allowed"], Enum.GetValues<GitHubClassSetting>().Select(GitHubWords.Setting), StringComparer.Ordinal);
        Assert.Equal(["Blocked", "Read only", "Read and write"], Enum.GetValues<GitHubAccess>().Select(GitHubWords.Level), StringComparer.Ordinal);
        Assert.Equal("Force push (with lease, never to the default branch)", GitHubWords.Label(GitHubActionClass.ForcePush));
        Assert.Equal("Qwen", GitHubWords.Who(new GitHubModel("local", "Qwen", true)));
        Assert.Equal("this model", GitHubWords.Who(null));
    }

    private static GitHubClasses Uniform(GitHubClassSetting setting) => new(setting, setting, setting, setting, setting, setting, setting);
}
