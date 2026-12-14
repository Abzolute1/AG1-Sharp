using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The owner's switch "Ask before a model writes to another repository after it has read outside content" (GitHub stage 2): on by default,
/// the guard asks at every access level; off, it does not ask in Full access and still asks in Standard and Autonomous. And a push's facts:
/// GitHub's default branch, never its name, makes a push to it its own class; a forced one is its own class, and to the default branch
/// refused at every setting.
/// </summary>
public sealed class GitHubSwitchesTests
{
    private static readonly GitHubFolder Folder = new("me/app", [], OwnPrivate: true);

    [Theory]
    [InlineData(true, SessionMode.FullAccess, true)]
    [InlineData(true, SessionMode.Standard, true)]
    [InlineData(true, SessionMode.Autonomous, true)]
    [InlineData(false, SessionMode.FullAccess, false)]
    [InlineData(false, SessionMode.Standard, true)]
    [InlineData(false, SessionMode.Autonomous, true)]
    public void The_guard_after_outside_content_asks_unless_the_owner_turned_it_off_for_full_access(bool on, SessionMode mode, bool asks)
    {
        GitHubAccessPolicy policy = GitHubAccessPolicy.Initial with { Switches = GitHubSwitches.Defaults with { AskAfterOutside = on } };
        var question = new GitHubQuestion("octo/hello", GitHubActionClass.Comment, mode, Tainted: true);

        GitHubVerdict verdict = GitHubDecision.Decide(policy, null, Folder, question, targetPrivate: null);

        Assert.Equal(asks ? GitHubOutcome.Ask : GitHubOutcome.Run, verdict.Outcome);
        Assert.Equal(asks ? AskReason.GitHubOtherRepository : null, GitHubDecision.Question(mode, tainted: true, verdict.Facts!));
    }

    [Fact]
    public void The_switches_start_with_the_guard_on_and_the_other_two_off()
    {
        Assert.Equal(new GitHubSwitches(AskAfterOutside: true, CoAuthor: false, FullRightsSignIn: false), GitHubAccessPolicy.Initial.SwitchesOrDefault);
    }

    [Theory]
    [InlineData(false, false, GitHubActionClass.Push, GitHubOutcome.Run)]
    [InlineData(true, false, GitHubActionClass.PushDefault, GitHubOutcome.Refuse)]
    [InlineData(false, true, GitHubActionClass.ForcePush, GitHubOutcome.Refuse)]
    [InlineData(true, true, GitHubActionClass.ForcePush, GitHubOutcome.Refuse)]
    public void A_pushs_class_comes_from_its_facts_and_the_first_table_allows_only_a_plain_push_to_another_branch(bool isDefault, bool forced, GitHubActionClass effective, GitHubOutcome outcome)
    {
        var question = new GitHubQuestion("me/app", GitHubActionClass.Push, SessionMode.Standard, Tainted: false, new GitHubPush("main", isDefault, forced));

        GitHubVerdict verdict = GitHubDecision.Decide(GitHubAccessPolicy.Initial, null, Folder, question, targetPrivate: true);

        Assert.Equal((effective, outcome), (question.EffectiveClass, verdict.Outcome));
    }

    [Fact]
    public void A_forced_push_to_the_default_branch_is_refused_even_when_every_push_is_allowed()
    {
        GitHubClasses all = GitHubClasses.Writes.Aggregate(GitHubClasses.Defaults, static (classes, actionClass) => classes.With(actionClass, GitHubClassSetting.Allowed));
        var question = new GitHubQuestion("me/app", GitHubActionClass.Push, SessionMode.FullAccess, Tainted: false, new GitHubPush("trunk", DefaultBranch: true, Forced: true));

        GitHubVerdict verdict = GitHubDecision.Decide(GitHubAccessPolicy.Initial with { DefaultClasses = all }, null, Folder, question, targetPrivate: true);

        Assert.Equal(GitHubOutcome.Refuse, verdict.Outcome);
        Assert.Contains("trunk", verdict.Sentence, StringComparison.Ordinal);
    }
}
