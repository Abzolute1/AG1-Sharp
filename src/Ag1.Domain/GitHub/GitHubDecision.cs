using Ag1.Domain.Policy;

namespace Ag1.Domain.GitHub;

/// <summary>
/// The one GitHub decision (the GitHub brief of 2026-12-03, decisions 3 and 4): given the owner's table, the session's model, the chat
/// folder's repositories, the access level, the taint and the action's class (for a push its branch, whether it is the default branch,
/// whether it is forced), it answers Run, Ask with the sentence the approval shows, or Refuse with the sentence the model and the user
/// read. The table refuses (Blocked, Read only, a class Off, a forced push to the default branch); then the access level decides:
/// Locked down asks for everything, reads included; Standard and Full access follow the table (Allowed runs, Ask first asks). One guard
/// stays in every level: after the session read untrusted content, a write to a repository other than the chat folder's, or to a public
/// repository while the folder's own is private, asks. Read-only levels reach no network and refuse.
/// </summary>
public static class GitHubDecision
{
    /// <summary>Decides <paramref name="question"/>. Stage 2's actions ask this, through the session's <see cref="Ports.IGitHub.Decide"/>.</summary>
    /// <param name="policy">The owner's table.</param>
    /// <param name="model">The session's model; null when not known.</param>
    /// <param name="folder">The chat folder's repositories.</param>
    /// <param name="question">What is asked.</param>
    /// <param name="targetPrivate">Whether the repository asked about is private; null when not known (then it counts as public).</param>
    public static GitHubVerdict Decide(GitHubAccessPolicy policy, GitHubModel? model, GitHubFolder folder, GitHubQuestion question, bool? targetPrivate)
    {
        ArgumentNullException.ThrowIfNull(question);
        GitHubVerdict table = Table(policy, model, folder, question, targetPrivate);
        if (table.Facts is not { } facts)
        {
            return table;
        }

        if (!Governs(question.Mode))
        {
            return new GitHubVerdict(GitHubOutcome.Refuse, GitHubWords.ModeRefused(question.Repository), null);
        }

        string what = question.What ?? GitHubWords.Verb(question.EffectiveClass);
        var sentences = new List<string>();
        if (question.Mode == SessionMode.Interactive)
        {
            sentences.Add(GitHubWords.LockedDown(question.Repository, what));
        }

        if (facts.Setting == GitHubClassSetting.Ask)
        {
            sentences.Add(GitHubWords.AskFirst(model, question.Repository, question.EffectiveClass));
        }

        if (question.Tainted && facts.Write && facts.Watched && Guards(question.Mode, facts))
        {
            sentences.Add(GitHubWords.Watched(question.Repository, folder, targetPrivate));
        }

        return Question(question.Mode, question.Tainted, facts) is null
            ? table
            : new GitHubVerdict(GitHubOutcome.Ask, string.Join(' ', sentences), facts);
    }

    /// <summary>
    /// What the owner's table alone says, before the access level and the taint: Refuse with its sentence, or Run or Ask with the facts
    /// the policy reads.
    /// </summary>
    public static GitHubVerdict Table(GitHubAccessPolicy policy, GitHubModel? model, GitHubFolder folder, GitHubQuestion question, bool? targetPrivate)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(question);
        string repository = question.Repository;
        GitHubActionClass actionClass = question.EffectiveClass;
        if (question.Push is { DefaultBranch: true } push && (push.Forced || actionClass == GitHubActionClass.ForcePush))
        {
            return new GitHubVerdict(GitHubOutcome.Refuse, GitHubWords.ForcedToDefault(repository, push.Branch), null);
        }

        GitHubGrant grant = policy.Grant(repository, model);
        GitHubClassSetting setting = grant.Of(actionClass);
        if (setting == GitHubClassSetting.Off)
        {
            return new GitHubVerdict(GitHubOutcome.Refuse, GitHubWords.Refused(repository, grant.Access, actionClass), null);
        }

        bool write = actionClass != GitHubActionClass.Read;
        var facts = new GitHubFacts(setting, write, Watched(folder, repository, targetPrivate), policy.SwitchesOrDefault.AskAfterOutside);
        return setting == GitHubClassSetting.Ask
            ? new GitHubVerdict(GitHubOutcome.Ask, GitHubWords.AskFirst(model, repository, actionClass), facts)
            : new GitHubVerdict(GitHubOutcome.Run, GitHubWords.Running(model, repository, question.What ?? GitHubWords.Verb(actionClass)), facts);
    }

    /// <summary>
    /// The access level's and the taint's part, which the policy applies to <paramref name="facts"/> (<see cref="PolicyEngine"/>): the
    /// reason to ask, or null to run. Only for the levels <see cref="Governs"/>.
    /// </summary>
    public static AskReason? Question(SessionMode mode, bool tainted, GitHubFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (mode == SessionMode.Interactive)
        {
            return AskReason.ModeRequiresApproval;
        }

        if (facts.Setting != GitHubClassSetting.Allowed)
        {
            return AskReason.GitHubAskFirst;
        }

        return tainted && facts.Write && facts.Watched && Guards(mode, facts) ? AskReason.GitHubOtherRepository : null;
    }

    /// <summary>Whether the guard after untrusted content asks in <paramref name="mode"/>: always, unless the owner turned it off for Full access.</summary>
    public static bool Guards(SessionMode mode, GitHubFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return facts.GuardInFullAccess || mode != SessionMode.FullAccess;
    }

    /// <summary>Whether the table decides GitHub in <paramref name="mode"/>: Locked down, Standard, Autonomous and Full access; the read-only levels reach no network.</summary>
    public static bool Governs(SessionMode mode) => mode is SessionMode.Interactive or SessionMode.Standard or SessionMode.Autonomous or SessionMode.FullAccess;

    /// <summary>
    /// Whether a write to <paramref name="repository"/> is one the guard after untrusted content watches: not one of the folder's, or
    /// public (or not known to be private) while the folder's own is private (or not known to be public).
    /// </summary>
    public static bool Watched(GitHubFolder folder, string repository, bool? targetPrivate)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return !folder.Contains(repository) || (!folder.IsOwn(repository) && targetPrivate != true && folder.OwnPrivate != false);
    }
}
