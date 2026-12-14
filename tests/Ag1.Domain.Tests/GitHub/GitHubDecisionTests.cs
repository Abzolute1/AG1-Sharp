using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The rules of the GitHub decision (2026-12-03) that the brief names outright, each on its own: a forced push to the default branch is
/// never allowed; Locked down asks for reads too; the read-only levels refuse; the guard after untrusted content asks in Full access as
/// well; and the sentences name the repository, the model and the folder as a person reads them.
/// </summary>
public sealed class GitHubDecisionTests
{
    private const string Repository = "acme/site";

    private static readonly GitHubModel Qwen = new("local", "Qwen", Local: true);
    private static readonly GitHubClasses AllAllowed = new(
        GitHubClassSetting.Allowed, GitHubClassSetting.Allowed, GitHubClassSetting.Allowed, GitHubClassSetting.Allowed, GitHubClassSetting.Allowed, GitHubClassSetting.Allowed, GitHubClassSetting.Allowed);

    private static readonly GitHubAccessPolicy Open = new(GitHubAccess.Write, [], AllAllowed);
    private static readonly GitHubFolder Own = new(Repository, [], OwnPrivate: true);

    [Fact]
    public void A_forced_push_to_the_default_branch_is_refused_whatever_the_table_level_and_model()
    {
        var push = new GitHubPush("main", DefaultBranch: true, Forced: true);
        GitHubAccessPolicy[] tables =
        [
            Open,
            Open with { Rules = [new GitHubAccessRule(Repository, "Qwen", GitHubAccess.Write, AllAllowed)] },
            GitHubAccessPolicy.Initial,
            GitHubAccessPolicy.Closed,
        ];
        foreach (GitHubAccessPolicy table in tables)
        {
            foreach (SessionMode mode in Enum.GetValues<SessionMode>())
            {
                foreach (GitHubActionClass actionClass in (GitHubActionClass[])[GitHubActionClass.Push, GitHubActionClass.PushDefault, GitHubActionClass.ForcePush])
                {
                    var question = new GitHubQuestion(Repository, actionClass, mode, Tainted: false, push);

                    GitHubVerdict verdict = GitHubDecision.Decide(table, Qwen, Own, question, targetPrivate: true);

                    Assert.Equal(GitHubOutcome.Refuse, verdict.Outcome);
                    Assert.Null(verdict.Facts);
                    Assert.Equal(GitHubWords.ForcedToDefault(Repository, "main"), verdict.Sentence);
                    Assert.Equal(verdict, GitHubDecision.Table(table, Qwen, Own, question, targetPrivate: true));
                }
            }
        }

        string sentence = GitHubWords.ForcedToDefault(Repository, "main");
        Assert.Contains("main, the default branch of acme/site, is never allowed", sentence, StringComparison.Ordinal);
        Assert.Contains("nothing was sent", sentence, StringComparison.Ordinal);
        Assert.Contains("open a pull request instead", sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_force_push_asked_as_its_class_to_the_default_branch_is_refused_even_when_the_push_does_not_say_forced()
    {
        var push = new GitHubPush("main", DefaultBranch: true, Forced: false);
        var question = new GitHubQuestion(Repository, GitHubActionClass.ForcePush, SessionMode.FullAccess, Tainted: false, push);

        GitHubVerdict verdict = GitHubDecision.Decide(Open, Qwen, Own, question, targetPrivate: true);

        Assert.Equal(GitHubOutcome.Refuse, verdict.Outcome);
        Assert.Equal(GitHubWords.ForcedToDefault(Repository, "main"), verdict.Sentence);
    }

    [Fact]
    public void A_push_is_its_own_class_by_its_branch_and_force()
    {
        Assert.Equal(GitHubActionClass.Push, new GitHubQuestion(Repository, GitHubActionClass.Push, SessionMode.Standard, false, new GitHubPush("feature", false, false)).EffectiveClass);
        Assert.Equal(GitHubActionClass.PushDefault, new GitHubQuestion(Repository, GitHubActionClass.Push, SessionMode.Standard, false, new GitHubPush("main", true, false)).EffectiveClass);
        Assert.Equal(GitHubActionClass.ForcePush, new GitHubQuestion(Repository, GitHubActionClass.Push, SessionMode.Standard, false, new GitHubPush("feature", false, true)).EffectiveClass);
        Assert.Equal(GitHubActionClass.ForcePush, new GitHubQuestion(Repository, GitHubActionClass.PushDefault, SessionMode.Standard, false, new GitHubPush("main", true, true)).EffectiveClass);
        Assert.Equal(GitHubActionClass.Push, new GitHubQuestion(Repository, GitHubActionClass.Push, SessionMode.Standard, false).EffectiveClass);
        Assert.Equal(GitHubActionClass.Comment, new GitHubQuestion(Repository, GitHubActionClass.Comment, SessionMode.Standard, false, new GitHubPush("main", true, true)).EffectiveClass);
    }

    [Fact]
    public void Locked_down_asks_before_a_read_and_says_so()
    {
        var question = new GitHubQuestion(Repository, GitHubActionClass.Read, SessionMode.Interactive, Tainted: false, What: "read issue #12");

        GitHubVerdict verdict = GitHubDecision.Decide(Open, Qwen, Own, question, targetPrivate: true);

        Assert.Equal(GitHubOutcome.Ask, verdict.Outcome);
        Assert.Equal("Locked down asks before every GitHub request: read issue #12 in acme/site.", verdict.Sentence);
        Assert.Equal(new GitHubFacts(GitHubClassSetting.Allowed, Write: false, Watched: false), verdict.Facts);
        Assert.Equal(AskReason.ModeRequiresApproval, GitHubDecision.Question(SessionMode.Interactive, tainted: false, verdict.Facts!));
    }

    [Theory]
    [InlineData(SessionMode.ReadOnly)]
    [InlineData(SessionMode.None)]
    public void A_level_that_reaches_no_network_refuses_even_a_read_and_says_where_to_change_it(SessionMode mode)
    {
        var question = new GitHubQuestion(Repository, GitHubActionClass.Read, mode, Tainted: false);

        GitHubVerdict verdict = GitHubDecision.Decide(Open, Qwen, Own, question, targetPrivate: true);

        Assert.False(GitHubDecision.Governs(mode));
        Assert.Equal(GitHubOutcome.Refuse, verdict.Outcome);
        Assert.Null(verdict.Facts);
        Assert.Equal("This chat's access level does not let models use GitHub; nothing was sent to acme/site. The user can change the access level of the chat.", verdict.Sentence);
    }

    [Theory]
    [InlineData(SessionMode.FullAccess)]
    [InlineData(SessionMode.Standard)]
    [InlineData(SessionMode.Autonomous)]
    public void After_untrusted_content_a_write_elsewhere_asks_in_every_level_and_a_write_to_the_folders_own_does_not(SessionMode mode)
    {
        var elsewhere = new GitHubQuestion("other/repo", GitHubActionClass.Comment, mode, Tainted: true);
        var own = elsewhere with { Repository = "ACME/SITE" };
        var read = elsewhere with { Class = GitHubActionClass.Read };
        var clean = elsewhere with { Tainted = false };

        GitHubVerdict asked = GitHubDecision.Decide(Open, Qwen, Own, elsewhere, targetPrivate: false);

        Assert.Equal(GitHubOutcome.Ask, asked.Outcome);
        Assert.Equal("This chat has read content from outside, and this writes to GitHub: other/repo is not this folder's repository (acme/site).", asked.Sentence);
        Assert.Equal(AskReason.GitHubOtherRepository, GitHubDecision.Question(mode, tainted: true, asked.Facts!));
        Assert.Equal(GitHubOutcome.Run, GitHubDecision.Decide(Open, Qwen, Own, own, targetPrivate: true).Outcome);
        Assert.Equal(GitHubOutcome.Run, GitHubDecision.Decide(Open, Qwen, Own, read, targetPrivate: false).Outcome);
        Assert.Equal(GitHubOutcome.Run, GitHubDecision.Decide(Open, Qwen, Own, clean, targetPrivate: false).Outcome);
    }

    [Fact]
    public void The_guard_watches_a_public_upstream_of_a_private_folder_and_says_why()
    {
        var folder = new GitHubFolder("me/fork", ["acme/site"], OwnPrivate: true);
        var question = new GitHubQuestion(Repository, GitHubActionClass.PullRequest, SessionMode.FullAccess, Tainted: true);

        GitHubVerdict publicUpstream = GitHubDecision.Decide(Open, Qwen, folder, question, targetPrivate: false);
        GitHubVerdict unknownUpstream = GitHubDecision.Decide(Open, Qwen, folder with { OwnPrivate = null }, question, targetPrivate: null);
        GitHubVerdict privateUpstream = GitHubDecision.Decide(Open, Qwen, folder, question, targetPrivate: true);
        GitHubVerdict publicFolder = GitHubDecision.Decide(Open, Qwen, folder with { OwnPrivate = false }, question, targetPrivate: false);
        GitHubVerdict noFolder = GitHubDecision.Decide(Open, Qwen, GitHubFolder.None, question, targetPrivate: true);

        Assert.Equal("This chat has read content from outside, and this writes to GitHub: acme/site is public while this folder's repository me/fork is private.", publicUpstream.Sentence);
        Assert.Equal("This chat has read content from outside, and this writes to GitHub: acme/site is not known to be private while this folder's repository me/fork may be private.", unknownUpstream.Sentence);
        Assert.Equal(GitHubOutcome.Run, privateUpstream.Outcome);
        Assert.Equal(GitHubOutcome.Run, publicFolder.Outcome);
        Assert.Equal("This chat has read content from outside, and this writes to GitHub: this chat's folder is not a repository on GitHub, so acme/site is not its own.", noFolder.Sentence);
    }

    [Fact]
    public void Every_reason_to_ask_is_said_in_one_sentence_each_in_order()
    {
        GitHubAccessPolicy table = Open with { DefaultClasses = AllAllowed with { Merge = GitHubClassSetting.Ask } };
        var question = new GitHubQuestion("other/repo", GitHubActionClass.Merge, SessionMode.Interactive, Tainted: true, What: "merge pull request #3");

        GitHubVerdict verdict = GitHubDecision.Decide(table, Qwen, Own, question, targetPrivate: null);

        Assert.Equal(GitHubOutcome.Ask, verdict.Outcome);
        Assert.Equal(
            "Locked down asks before every GitHub request: merge pull request #3 in other/repo. "
            + "Your GitHub settings ask before Qwen may merge and close pull requests in other/repo. "
            + "This chat has read content from outside, and this writes to GitHub: other/repo is not this folder's repository (acme/site).",
            verdict.Sentence);
    }

    [Fact]
    public void A_run_names_the_model_or_this_model_and_what_it_does()
    {
        var question = new GitHubQuestion(Repository, GitHubActionClass.Comment, SessionMode.Standard, Tainted: false, What: "comment on issue #12");

        Assert.Equal("Qwen may comment on issue #12 in acme/site.", GitHubDecision.Decide(Open, Qwen, Own, question, true).Sentence);
        Assert.Equal("This model may comment on issue #12 in acme/site.", GitHubDecision.Decide(Open, null, Own, question, true).Sentence);
        Assert.Equal("This model may comment and open issues in acme/site.", GitHubDecision.Decide(Open, new GitHubModel("x", string.Empty, false), Own, question with { What = null }, true).Sentence);
    }

    [Fact]
    public void A_refusal_names_the_repository_the_class_and_where_to_turn_it_on()
    {
        GitHubAccessPolicy table = Open with { DefaultClasses = AllAllowed with { Workflows = GitHubClassSetting.Off } };
        var question = new GitHubQuestion(Repository, GitHubActionClass.Workflows, SessionMode.FullAccess, Tainted: false);

        GitHubVerdict verdict = GitHubDecision.Decide(table, Qwen, Own, question, targetPrivate: true);

        Assert.Equal(GitHubOutcome.Refuse, verdict.Outcome);
        Assert.Equal(
            "The user's GitHub settings do not let this model re-run and start workflows in acme/site; nothing was sent. Do not try to do it another way; tell the user what you would have done. The user can turn it on in Settings, GitHub, under acme/site.",
            verdict.Sentence);
    }

    [Fact]
    public void The_watched_rule_reads_the_folder_case_blind()
    {
        var folder = new GitHubFolder("Acme/Site", ["Upstream/Site"], OwnPrivate: true);

        Assert.False(GitHubDecision.Watched(folder, "acme/site", targetPrivate: null));
        Assert.True(GitHubDecision.Watched(folder, "upstream/site", targetPrivate: false));
        Assert.False(GitHubDecision.Watched(folder, "UPSTREAM/SITE", targetPrivate: true));
        Assert.True(GitHubDecision.Watched(folder, "someone/else", targetPrivate: true));
        Assert.True(GitHubDecision.Watched(GitHubFolder.None, "acme/site", targetPrivate: true));
    }
}
