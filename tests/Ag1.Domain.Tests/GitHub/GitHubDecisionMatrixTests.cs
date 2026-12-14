using Ag1.Domain.Containment;
using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;
using Ag1.Domain.Tests.Policy;

namespace Ag1.Domain.Tests.GitHub;

/// <summary>
/// The GitHub decision (<see cref="GitHubDecision"/>, 2026-12-03) against a plain restatement of the brief, for every combination: each
/// class (a push plain, to the default branch, forced, or both), the default level, the class's setting, both caps, the model's kind,
/// every access level, the taint, and where the repository stands to the chat folder with what is known of either's visibility. For
/// each, the outcome, the sentence (which repository, why, where to change it), the facts and the policy's answer must be the brief's.
/// </summary>
public sealed class GitHubDecisionMatrixTests
{
    private const string Repository = "acme/site";

    private static readonly GitHubModel Local = new("local", "qwen3.6-35b-a3b", Local: true);
    private static readonly GitHubModel Cloud = new("anthropic", "claude-opus-5-5", Local: false);

    private static readonly GitHubModel?[] Models = [Local, Cloud, null];
    private static readonly GitHubAccess[] Levels = [GitHubAccess.None, GitHubAccess.Read, GitHubAccess.Write];
    private static readonly GitHubClassSetting[] Settings = [GitHubClassSetting.Off, GitHubClassSetting.Ask, GitHubClassSetting.Allowed];
    private static readonly SessionMode[] Modes = [SessionMode.Interactive, SessionMode.Standard, SessionMode.FullAccess, SessionMode.Autonomous, SessionMode.ReadOnly, SessionMode.None];
    private static readonly bool?[] Visibility = [true, false, null];
    private static readonly string[] Places = ["own", "other remote", "not in folder", "no folder"];

    /// <summary>The class asked about, and for a push its branch, whether it is the default branch, whether it is forced.</summary>
    public static TheoryData<string, string?> Questions => new()
    {
        { "Read", null },
        { "Comment", null },
        { "PullRequest", null },
        { "Merge", null },
        { "Workflows", null },
        { "Push", null },
        { "Push", "feature|false|false" },
        { "Push", "main|true|false" },
        { "Push", "feature|false|true" },
        { "Push", "main|true|true" },
        { "PushDefault", null },
        { "ForcePush", null },
    };

    [Theory]
    [MemberData(nameof(Questions))]
    public void Every_combination_decides_as_the_brief_says(string asked, string? pushed)
    {
        GitHubActionClass actionClass = Enum.Parse<GitHubActionClass>(asked);
        GitHubPush? push = pushed?.Split('|') is [{ } branch, { } toDefault, { } forced] ? new GitHubPush(branch, bool.Parse(toDefault), bool.Parse(forced)) : null;
        GitHubActionClass effective = Effective(actionClass, push);
        var failures = new List<string>();
        int cases = 0;
        foreach (GitHubAccess level in Levels)
        {
            foreach (GitHubClassSetting setting in Settings)
            {
                foreach (GitHubAccess capLocal in Levels)
                {
                    foreach (GitHubAccess capCloud in Levels)
                    {
                        var policy = new GitHubAccessPolicy(level, [], ClassesFor(effective, setting), new GitHubModelCaps(capLocal, capCloud));
                        foreach (GitHubModel? model in Models)
                        {
                            foreach (SessionMode mode in Modes)
                            {
                                foreach (bool tainted in (bool[])[false, true])
                                {
                                    foreach (string place in Places)
                                    {
                                        foreach (bool? ownPrivate in Visibility)
                                        {
                                            foreach (bool? targetPrivate in Visibility)
                                            {
                                                cases++;
                                                var question = new GitHubQuestion(Repository, actionClass, mode, tainted, push);
                                                var setup = new Setup(policy, setting, model, mode, tainted, Folder(place, ownPrivate), place, targetPrivate, push, effective);
                                                if (Check(question, setup) is { } failure && failures.Count < 20)
                                                {
                                                    failures.Add(failure);
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        Assert.Equal(3 * 3 * 3 * 3 * 3 * 6 * 2 * 4 * 3 * 3, cases);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>The brief's answer for <paramref name="setup"/>, compared with the decision's and the policy's; null when they agree.</summary>
    private static string? Check(GitHubQuestion question, Setup setup)
    {
        GitHubVerdict verdict = GitHubDecision.Decide(setup.Policy, setup.Model, setup.Folder, question, setup.TargetPrivate);
        (GitHubOutcome outcome, string sentence, GitHubFacts? facts, AskReason? reason) = Expected(setup);
        string where = $"{setup} -> {verdict.Outcome}: {verdict.Sentence}";
        if (verdict.Outcome != outcome || !string.Equals(verdict.Sentence, sentence, StringComparison.Ordinal) || verdict.Facts != facts)
        {
            return $"{where}\n  expected {outcome}: {sentence} with {facts}";
        }

        if (!verdict.Sentence.Contains(Repository, StringComparison.Ordinal))
        {
            return $"{where}\n  the sentence does not name {Repository}";
        }

        bool byTable = outcome == GitHubOutcome.Refuse && setup.Push is not { Forced: true, DefaultBranch: true } && !string.Equals(sentence, GitHubWords.ModeRefused(Repository), StringComparison.Ordinal);
        if (byTable && !verdict.Sentence.Contains(GitHubWords.Where, StringComparison.Ordinal))
        {
            return $"{where}\n  a refusal by the table does not say where to change it";
        }

        if (facts is null)
        {
            return null;
        }

        // The policy, given the facts the decision handed it, answers as the decision did: with somebody to ask, and with nobody.
        ActionFacts action = Facts.Of(ToolEffect.Network, ContainmentTier.ReadOnly, "github") with { Egress = true, ExternalWrite = facts.Write, GitHub = facts };
        PolicyState state = Facts.State(setup.Mode) with { Tainted = setup.Tainted };
        string policy = Facts.Text(PolicyEngine.Decide(state, action));
        string headless = Facts.Text(PolicyEngine.Decide(state with { PresenterAttached = false }, action));
        string wanted = reason is { } why ? $"Ask:{why}" : "Allow";
        string wantedHeadless = reason is null ? "Allow" : "Deny:Headless";
        return string.Equals(policy, wanted, StringComparison.Ordinal) && string.Equals(headless, wantedHeadless, StringComparison.Ordinal)
            ? null
            : $"{where}\n  the policy said {policy} and headless {headless}; expected {wanted} and {wantedHeadless}";
    }

    /// <summary>The brief, written out plainly: the outcome, the exact sentence, the facts the policy reads, and the policy's reason to ask.</summary>
    private static (GitHubOutcome Outcome, string Sentence, GitHubFacts? Facts, AskReason? Reason) Expected(Setup setup)
    {
        GitHubActionClass effective = setup.Effective;
        if (setup.Push is { Forced: true, DefaultBranch: true } push)
        {
            return (GitHubOutcome.Refuse, GitHubWords.ForcedToDefault(Repository, push.Branch), null, null);
        }

        // Never more than the cap of the model's kind; for a model not known, the stricter of the two.
        GitHubModelCaps caps = setup.Policy.CapsOrNone;
        GitHubAccess cap = setup.Model is null ? Min(caps.Local, caps.Cloud) : setup.Model.Local ? caps.Local : caps.Cloud;
        GitHubAccess access = Min(setup.Policy.Default, cap);
        bool runs = effective == GitHubActionClass.Read ? access >= GitHubAccess.Read : access == GitHubAccess.Write && setup.Setting != GitHubClassSetting.Off;
        if (!runs)
        {
            return (GitHubOutcome.Refuse, GitHubWords.Refused(Repository, access, effective), null, null);
        }

        if (setup.Mode is not (SessionMode.Interactive or SessionMode.Standard or SessionMode.FullAccess or SessionMode.Autonomous))
        {
            return (GitHubOutcome.Refuse, GitHubWords.ModeRefused(Repository), null, null);
        }

        GitHubClassSetting setting = effective == GitHubActionClass.Read ? GitHubClassSetting.Allowed : setup.Setting;
        bool write = effective != GitHubActionClass.Read;
        bool watched = setup.Place switch
        {
            "own" => false,
            "other remote" => setup.TargetPrivate != true && setup.Folder.OwnPrivate != false,
            _ => true,
        };
        var facts = new GitHubFacts(setting, write, watched);
        bool lockedDown = setup.Mode == SessionMode.Interactive;
        bool askFirst = setting == GitHubClassSetting.Ask;
        bool guard = setup.Tainted && write && watched;
        if (!lockedDown && !askFirst && !guard)
        {
            return (GitHubOutcome.Run, GitHubWords.Running(setup.Model, Repository, GitHubWords.Verb(effective)), facts, null);
        }

        var sentences = new List<string>();
        if (lockedDown)
        {
            sentences.Add(GitHubWords.LockedDown(Repository, GitHubWords.Verb(effective)));
        }

        if (askFirst)
        {
            sentences.Add(GitHubWords.AskFirst(setup.Model, Repository, effective));
        }

        if (guard)
        {
            sentences.Add(GitHubWords.Watched(Repository, setup.Folder, setup.TargetPrivate));
        }

        AskReason reason = lockedDown ? AskReason.ModeRequiresApproval : askFirst ? AskReason.GitHubAskFirst : AskReason.GitHubOtherRepository;
        return (GitHubOutcome.Ask, string.Join(' ', sentences), facts, reason);
    }

    /// <summary>The class a question is in: a forced push is a force push, one to the default branch a push to it; a class named is kept.</summary>
    private static GitHubActionClass Effective(GitHubActionClass actionClass, GitHubPush? push) => actionClass switch
    {
        GitHubActionClass.Push when push is { Forced: true } => GitHubActionClass.ForcePush,
        GitHubActionClass.Push when push is { DefaultBranch: true } => GitHubActionClass.PushDefault,
        _ => actionClass,
    };

    /// <summary>
    /// Settings in which <paramref name="effective"/> has <paramref name="setting"/> and every other class the opposite, so that reading
    /// the wrong class shows. A read has no setting: every class has <paramref name="setting"/>, and the read must not care.
    /// </summary>
    private static GitHubClasses ClassesFor(GitHubActionClass effective, GitHubClassSetting setting)
    {
        GitHubClassSetting other = effective == GitHubActionClass.Read ? setting : setting == GitHubClassSetting.Allowed ? GitHubClassSetting.Off : GitHubClassSetting.Allowed;
        GitHubClasses all = new(other, other, other, other, other, other, other);
        return all.With(effective, setting);
    }

    private static GitHubFolder Folder(string place, bool? ownPrivate) => place switch
    {
        "own" => new GitHubFolder("ACME/Site", [], ownPrivate),
        "other remote" => new GitHubFolder("me/site", ["acme/site"], ownPrivate),
        "not in folder" => new GitHubFolder("me/site", ["upstream/site"], ownPrivate),
        _ => new GitHubFolder(null, [], ownPrivate),
    };

    private static GitHubAccess Min(GitHubAccess one, GitHubAccess other) => one < other ? one : other;

    private sealed record Setup(
        GitHubAccessPolicy Policy,
        GitHubClassSetting Setting,
        GitHubModel? Model,
        SessionMode Mode,
        bool Tainted,
        GitHubFolder Folder,
        string Place,
        bool? TargetPrivate,
        GitHubPush? Push,
        GitHubActionClass Effective)
    {
        public override string ToString() =>
            $"[{Effective} {Push} level {Policy.Default} setting {Setting} caps {Policy.CapsOrNone.Local}/{Policy.CapsOrNone.Cloud} model {Model?.Name ?? "unknown"} {Mode} tainted {Tainted} {Place} own private {Folder.OwnPrivate} target private {TargetPrivate}]";
    }
}
