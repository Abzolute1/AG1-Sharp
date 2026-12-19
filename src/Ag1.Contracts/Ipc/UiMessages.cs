using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Ipc;

/// <summary>A body with nothing in it.</summary>
public sealed record EmptyBody;

/// <summary><c>session.create</c>.</summary>
/// <param name="WorkspaceId">The granted workspace; absent for a chat with no folder, which works in the Host's own folder (2026-12-03).</param>
/// <param name="Transcript">A transcript (format v1) the session's model replays; accepted only by an offline Host.</param>
/// <param name="Mode">
/// The session's own access level (<c>session.mode.set</c> changes it later): <c>standard</c>, <c>full-access</c> or
/// <c>locked-down</c>, or an older name; absent to follow the policy's. One looser than the policy's asks an owner, and is
/// refused to an automation connection.
/// </param>
public sealed record SessionCreateBody(WorkspaceId? WorkspaceId = null, string? Transcript = null, string? Mode = null);

/// <summary>Names a session.</summary>
public sealed record SessionRefBody(SessionId SessionId);

/// <summary>A session as the Host describes it.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="WorkspaceId">Its workspace.</param>
/// <param name="State"><c>active</c>, <c>suspended</c> or <c>closed</c>.</param>
/// <param name="Tainted">Whether it has taken in content from outside the workspace.</param>
/// <param name="Mode">Its own mode (revision 19, B-P3-07); absent when it follows the policy's.</param>
/// <param name="Run">
/// In <c>session.list</c>: its run state, one of <see cref="SessionRunStates"/> (plan revision 73, row D-P6-03); absent
/// elsewhere.
/// </param>
/// <param name="Title">
/// In <c>session.list</c>: its first goal's objective, else its first prompt's first line, cut at 80 characters (plan revision
/// 89, C34); absent before its first turn and elsewhere.
/// </param>
/// <param name="LastActivityUtc">In <c>session.list</c>: when its last event happened (C34); absent with none and elsewhere.</param>
/// <param name="Pinned">In <c>session.list</c>: true when the owner pinned it (<c>session.pin</c>); absent otherwise.</param>
/// <param name="Archived">In <c>session.list</c>: true when it is archived (<c>session.archive</c>), listed only when asked for; absent otherwise.</param>
/// <param name="Busy">In <c>session.list</c>: true while a turn the Host was sent for it has not ended (audit 2026-12-02, P7); absent otherwise.</param>
/// <param name="Asking">In <c>session.list</c>: true while a question of it waits for an owner's answer; absent otherwise.</param>
/// <param name="Renamed">In <c>session.list</c>: true when <paramref name="Title"/> is the owner's own (<c>session.rename</c>); absent otherwise.</param>
/// <param name="Agents">
/// In <c>session.list</c>: its agents limit in force (parallel subagents of 2026-12-03), with <paramref name="AgentsRunning"/> what a
/// client shows as "3 of 4 agents working"; absent elsewhere.
/// </param>
/// <param name="AgentsRunning">In <c>session.list</c>: how many of its subagents run now; absent elsewhere.</param>
/// <param name="Ultra">In <c>session.list</c>: true when its turns run as Ultra orchestrations; absent when they do not.</param>
/// <param name="Repository">
/// In <c>session.list</c> (2026-12-03): true when its folder is in a Git repository, read by the Host from the repository's files at each
/// listing, without running Git; absent when it is not, or for a session whose folder is not granted any more.
/// </param>
/// <param name="Branch">In <c>session.list</c>: the repository's current branch, such as <c>main</c>; absent when no branch is checked out or it is no repository.</param>
/// <param name="Goal">
/// In <c>session.list</c> (plan revision 165, row D-P8-87): the phase of its latest goal in camel case, as <c>goal.read</c> gives it,
/// ended ones included; absent when it never had one, and elsewhere.
/// </param>
/// <param name="Instructions">
/// In the answers of <c>session.create</c> and <c>session.resume</c> (2026-12-10): the project's standing instructions the session's next
/// turn gives the model, as its folder holds them now; absent when there is no such file or the owner turned them off, and elsewhere.
/// </param>
/// <param name="Waiting">
/// In <c>session.list</c> asked with <c>waiting: true</c> (2026-12-11): what of the session waits for the owner's answer, one of <see cref="SessionWaiting"/>: a submitted
/// plan, an approval, the harness's offer to plan a goal first, or a decision card; absent when nothing waits, when not asked for, and elsewhere. A plan or an
/// approval is also <c>run: needsApproval</c> and <c>asking</c>, as before; an offer or a card leaves those as they were.
/// </param>
/// <param name="WaitingFor">
/// With <paramref name="Waiting"/>: what it is, in a line: the plan's title, the tool asked about, or the card's question; absent otherwise.
/// </param>
public sealed record SessionInfoBody(
    SessionId SessionId,
    WorkspaceId WorkspaceId,
    string State,
    bool Tainted,
    string? Mode = null,
    string? Run = null,
    string? Title = null,
    DateTimeOffset? LastActivityUtc = null,
    bool? Pinned = null,
    bool? Archived = null,
    bool? Busy = null,
    bool? Asking = null,
    bool? Renamed = null,
    int? Agents = null,
    int? AgentsRunning = null,
    bool? Ultra = null,
    bool? Repository = null,
    string? Branch = null,
    string? Goal = null,
    InstructionsBody? Instructions = null,
    string? Waiting = null,
    string? WaitingFor = null);

/// <summary>What of a session waits for the owner's answer, as <c>session.list</c> names it (2026-12-11).</summary>
public static class SessionWaiting
{
    /// <summary>A plan a plan-first goal submitted, which only the owner accepts or rejects.</summary>
    public const string Plan = "plan";

    /// <summary>A question about an action: run it or not.</summary>
    public const string Approval = "approval";

    /// <summary>The harness's offer to plan a large goal first, a card with "Plan first" and "Start now".</summary>
    public const string PlanOffer = "planOffer";

    /// <summary>A decision card the model's answer ended with, its replies waiting to be pressed or written.</summary>
    public const string Decision = "decision";
}

/// <summary>
/// The project's standing instructions a session gives the model (2026-12-10): the <c>AGENTS.md</c>, or else the <c>CLAUDE.md</c>, in the
/// root of its folder.
/// </summary>
/// <param name="File">The file's name as the folder holds it.</param>
/// <param name="Bytes">Its size in bytes.</param>
/// <param name="SentBytes">How many of its bytes the model is given: all of them, or its first lines when it is larger than the model is given.</param>
/// <param name="Problem">Why the file is not given to the model, in plain words, such as that it is not UTF-8 text; absent when it is given.</param>
public sealed record InstructionsBody(string File, long Bytes, long SentBytes, string? Problem = null);

/// <summary>The response of <c>session.list</c>.</summary>
public sealed record SessionListBody(IReadOnlyList<SessionInfoBody> Sessions);

/// <summary><c>prompt.send</c>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Prompt">The owner's words.</param>
/// <param name="Attachments">
/// Files attached to the message (2026-12-03), at most 8: each a path inside the session's folder, relative to it; or, for a chat with
/// no folder and from the owner's window only, the full path of a file anywhere on this PC, at most 1 MB, which is copied into the chat's
/// folder under <c>attachments\&lt;session&gt;\</c> first. Each is placed in the message as the <c>read</c> tool would return it (its
/// first 2,000 lines within the read budget), in a block <c>&lt;attached-file path="…" chars="N"&gt;</c> … <c>&lt;/attached-file&gt;</c>
/// that the model is shown as a <c>read</c> result, and journaled with the prompt; <c>conversation.read</c> gives the prompt with the
/// blocks. Text files only: a file that is not text is refused, and nothing is sent.
/// </param>
/// <param name="Offer">
/// Present only when the owner pressed a reply of the session's open offer (the decision card of 2026-12-10): which one. The prompt is
/// then that reply's text exactly, and the journal records it as chosen; otherwise, or from any but an owner connection, it is recorded as
/// a reply of the owner's own. Absent from a client before it.
/// </param>
public sealed record PromptSendBody(SessionId SessionId, string Prompt, IReadOnlyList<string>? Attachments = null, PromptOfferBody? Offer = null)
{
    /// <summary>Image capabilities for this owner message alone. Omitted by ordinary text clients.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Model.ImageTool? Images { get; init; }
}

/// <summary>The reply of an offer the owner pressed (the decision card of 2026-12-10).</summary>
/// <param name="TurnId">The turn whose offer it is.</param>
/// <param name="Choice">The index of the reply, from 0.</param>
public sealed record PromptOfferBody(TurnId TurnId, int Choice);

/// <summary>A non-negotiable goal requirement and the pinned verifier that independently proves it.</summary>
/// <param name="Id">A stable identifier within the goal.</param>
/// <param name="Text">What must be true at completion.</param>
/// <param name="VerifierId">The goal-start verifier that proves the requirement.</param>
public sealed record GoalRequirementBody(string Id, string Text, string VerifierId);

/// <summary><c>goal.start</c> (plan revision 43, G2): answered with the <c>TurnResultBody</c> of the turn that starts the goal.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Objective">What the goal achieves.</param>
/// <param name="Criteria">Its acceptance criteria; none when null.</param>
/// <param name="Mode"><c>direct</c> or <c>planFirst</c>.</param>
/// <param name="AllowTestChanges">Whether the goal may change what its verifiers protect.</param>
/// <param name="Budgets">
/// Its budgets (plan revision 165, row D-P8-87); the defaults when absent. Each is at least 1 and at most ten times its default, or the
/// goal does not start.
/// </param>
/// <param name="Requirements">Non-negotiable requirements with a pinned proof verifier; null when none.</param>
/// <param name="Rigorous">
/// True to start the goal as rigorous (2026-12-10): it also pins each active verifier's strength check, and cannot complete until its tests
/// were shown to notice changes of the code. Absent, or false, for an ordinary goal.
/// </param>
/// <param name="Specs">
/// The files, relative to the workspace root, that are the goal's specification (2026-12-10): a plan-first goal's plan is submitted
/// only once each is read whole in the goal, and its steps cite their lines. Null when none.
/// </param>
/// <param name="PlanByRule">
/// Whether the owner accepts in advance a plan-first goal's plan that passes the harness's checks (2026-12-10); the acceptance is
/// recorded as by rule. Null or false: the owner answers the plan.
/// </param>
/// <param name="NoPlanOffer">
/// True to start the goal as given even when it is large and the owner's setting offers plan first (2026-12-11), as a script does: no
/// card, and nothing is recorded as declined. Null or false: the setting decides.
/// </param>
public sealed record GoalStartBody(
    SessionId SessionId,
    string Objective,
    IReadOnlyList<string>? Criteria = null,
    string Mode = GoalModes.Direct,
    bool AllowTestChanges = false,
    GoalBudgetBody? Budgets = null,
    IReadOnlyList<GoalRequirementBody>? Requirements = null,
    bool? Rigorous = null,
    IReadOnlyList<string>? Specs = null,
    bool? PlanByRule = null,
    bool? NoPlanOffer = null);

/// <summary><c>goal.cancel</c> (G2).</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Reason">Why; "cancelled by the user" when null.</param>
public sealed record GoalCancelBody(SessionId SessionId, string? Reason = null);

/// <summary><c>goal.review</c> (plan revision 46, T3): the owner's answer to the review of the session's goal.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Decision"><c>accept</c> or <c>return</c>.</param>
public sealed record GoalReviewBody(SessionId SessionId, string Decision);

/// <summary>The response of an approved <c>goal.review</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Phase">Its phase now: <c>completed</c> or <c>executing</c>.</param>
public sealed record GoalReviewResultBody(GoalId GoalId, string Phase);

/// <summary>The response of an approved <c>goal.resume</c> (plan revision 47, B9).</summary>
/// <param name="GoalId">The goal, executing again.</param>
/// <param name="TurnId">With a message (2026-12-11, <c>Say</c>): the turn that carries it, which has started; absent otherwise.</param>
public sealed record GoalResumeResultBody(GoalId GoalId, TurnId? TurnId = null);

/// <summary>The response of an approved <c>budget.resolve</c> (plan revision 47, B10).</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Reviewed">How many reservations were reviewed; they stay charged in full.</param>
public sealed record BudgetResolveResultBody(GoalId GoalId, int Reviewed);

/// <summary>The body of <c>op.undo</c>: the write or edit to undo.</summary>
public sealed record OpUndoBody(OperationId OperationId);

/// <summary>The result of <c>op.undo</c>: <c>completed</c>, or <c>not_applied</c> with the reason nothing was written.</summary>
public sealed record OpUndoResultBody(OperationId OperationId, SessionId SessionId, string Outcome, string? Reason = null);

/// <summary>The words of a review's answer on the wire.</summary>
public static class GoalReviewDecisions
{
    /// <summary>The goal is completed.</summary>
    public const string Accept = "accept";

    /// <summary>The goal goes back to the work.</summary>
    public const string Return = "return";
}

/// <summary>The words of a goal's mode on the wire.</summary>
public static class GoalModes
{
    /// <summary>Executed at once.</summary>
    public const string Direct = "direct";

    /// <summary>Planned first, read-only, until the user accepts a plan.</summary>
    public const string PlanFirst = "planFirst";
}

/// <summary>How a turn ended.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Outcome">How it ended, as journaled.</param>
/// <param name="Requests">How many model requests it made.</param>
/// <param name="FinalText">The text of the model's last answer.</param>
/// <param name="BlockedOnApproval">Whether an action was denied only because nobody could be asked.</param>
/// <param name="ErrorCode">The code of the error that ended it, when it failed.</param>
/// <param name="ErrorMessage">
/// What that error says, when it failed (audit 2026-12-02, P3): for a provider's failure its own words, redacted and cut at 512
/// characters, and the id of the request. Untrusted text, shown and never interpreted; absent otherwise.
/// </param>
public sealed record TurnResultBody(TurnId TurnId, TurnOutcome Outcome, int Requests, string FinalText, bool BlockedOnApproval, string? ErrorCode = null, string? ErrorMessage = null);

/// <summary><c>approval.answer</c>: the decision and the digest the client displayed.</summary>
/// <param name="ApprovalId">The approval answered.</param>
/// <param name="ActionDigest">The digest of the action the client displayed.</param>
/// <param name="Decision">Approve or deny.</param>
/// <param name="Displayed">Each field's display digest, once every field was shown in full.</param>
/// <param name="HelloVerified">
/// True when Windows Hello confirmed the person approving (plan revision 92, C36); a question with <c>helloRequired</c> is
/// approved only with it.
/// </param>
/// <param name="ForSession">With an approval of a <c>FullRights</c> question, or of a web fetch's <c>NewNetworkOrigin</c> (its site): allow it for the rest of the session too (2026-12-03).</param>
/// <param name="Reason">
/// With a denial of a plan (<c>PlanAcceptance</c>), what the owner says of it, at most <see cref="ApprovalLimits.MaxReason"/> characters
/// (2026-12-10): the model is told, and revises the plan. Ignored for every other question and decision.
/// </param>
/// <param name="Unattended">
/// With a denial (2026-12-11): true when nobody is at the client to decide, so that it denies only so as not to keep an unattended run
/// waiting. The model is told that nobody was there to approve the action, never that the user said no. The Host never takes such an
/// answer for a plan (<c>PlanAcceptance</c>), which only the owner answers. Absent otherwise.
/// </param>
public sealed record ApprovalAnswerBody(ApprovalId ApprovalId, Sha256Digest ActionDigest, ApprovalDecision Decision, IReadOnlyList<Sha256Digest>? Displayed = null, bool? HelloVerified = null, bool? ForSession = null, string? Reason = null, bool? Unattended = null);

/// <summary>The bounds of <c>approval.answer</c> (2026-12-10).</summary>
public static class ApprovalLimits
{
    /// <summary>The most characters of what the owner says when denying a plan.</summary>
    public const int MaxReason = 500;
}

/// <summary>Whether an answer was for a pending approval and carried its digest.</summary>
public sealed record ApprovalAnswerResultBody(bool Accepted);

/// <summary>One labelled value of an action.</summary>
/// <param name="Label">What it is.</param>
/// <param name="Value">All of it.</param>
/// <param name="Detail">True for what the Host fixed, shown under Details and not read-gated (plan revision 97, C41); absent otherwise.</param>
public sealed record ApprovalFieldBody(string Label, string Value, bool? Detail = null);

/// <summary>The event <c>approval.requested</c>: everything an approver must be shown (§7.10).</summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="ActionDigest">The digest of the action; the answer carries it back.</param>
/// <param name="Tool">The tool, or for a host-control action the method that asks.</param>
/// <param name="Effect">The effect; <c>HostControl</c> for a host-control action.</param>
/// <param name="Fields">The action, as labelled values in view order.</param>
/// <param name="Reasons">Why it is asked.</param>
/// <param name="ExpiresUtc">When the request lapses.</param>
/// <param name="Tainted">Whether the session has taken in content from outside the workspace.</param>
/// <param name="Subject">
/// What is asked about (revision 19, S-P3-28): <c>operation</c>, <c>workspace.grant</c>, <c>workspace.revoke</c> or
/// <c>policy.set</c>.
/// </param>
/// <param name="SessionId">The session of an operation; absent for a host-control action.</param>
/// <param name="Tier">The tier an operation would run in; absent for a host-control action.</param>
/// <param name="TaintSources">Where a tainted session's untrusted content came from (plan revision 83, C28); absent when untainted.</param>
/// <param name="HelloRequired">True when an Approve needs Windows Hello as well (plan revision 92, C36); absent when it does not.</param>
/// <param name="Small">
/// True when the owner's setting "Approval cards: Small" (2026-12-13) lets this be approved from the small card, the answer listing truthfully
/// the fields it showed in full; absent when every field must be shown in full first, and the presenter then shows the card whole.
/// </param>
public sealed record ApprovalRequestedBody(
    ApprovalId ApprovalId,
    Sha256Digest ActionDigest,
    string Tool,
    ToolEffect Effect,
    IReadOnlyList<ApprovalFieldBody> Fields,
    IReadOnlyList<AskReason> Reasons,
    DateTimeOffset ExpiresUtc,
    bool Tainted,
    string Subject = ApprovalSubjects.Operation,
    SessionId? SessionId = null,
    ContainmentTier? Tier = null,
    IReadOnlyList<string>? TaintSources = null,
    bool? HelloRequired = null,
    bool? Small = null)
{
    /// <summary>What a presenter reports in <c>approval.answer</c> once it has shown every field in full (revision 19, S-P3-42).</summary>
    public IReadOnlyList<Sha256Digest> DisplayDigests() => ApprovalField.Reported(Fields.Select(static field => new ApprovalField(field.Label, field.Value, field.Detail == true)));
}

/// <summary>The event <c>approval.closed</c>.</summary>
/// <param name="ApprovalId">The approval whose question is no longer open.</param>
/// <param name="Reason">Why (revision 19, S-P3-24): <c>answered</c>, <c>expired</c>, <c>cancelled</c> or <c>policyChanged</c>.</param>
public sealed record ApprovalClosedBody(ApprovalId ApprovalId, string? Reason = null);

/// <summary><c>journal.read</c>: at most <paramref name="Max"/> events from <paramref name="FromSeq"/> on.</summary>
public sealed record JournalReadBody(long FromSeq, int Max);

/// <summary>One journal event as a client sees it.</summary>
public sealed record JournalEventBody(long Seq, string Stream, long StreamSeq, string Type, int SchemaVersion, DateTimeOffset OccurredUtc, JsonElement Payload);

/// <summary>The response of <c>journal.read</c>.</summary>
public sealed record JournalReadResultBody(IReadOnlyList<JournalEventBody> Events, long Head);

/// <summary><c>events.subscribe</c>: journal events from <paramref name="FromSeq"/> on, then everything new.</summary>
public sealed record SubscribeBody(long FromSeq);

/// <summary>The response of <c>events.subscribe</c>: the journal's head when the stream began.</summary>
public sealed record SubscribedBody(long Head);

/// <summary>The event <c>turn.text</c>.</summary>
public sealed record TurnTextBody(SessionId SessionId, TurnId TurnId, string Text);

/// <summary>The event <c>turn.rate</c> (plan revision 75, C18): the server's own figures for the request so far, cumulative.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="PromptTokens">The prompt tokens the server processed, not counting those read from its cache.</param>
/// <param name="PromptMicros">The time it took to process them, in microseconds.</param>
/// <param name="Generated">The tokens it generated.</param>
/// <param name="GeneratedMicros">The time it took to generate them, in microseconds.</param>
public sealed record TurnRateBody(SessionId SessionId, TurnId TurnId, int PromptTokens, long PromptMicros, int Generated, long GeneratedMicros);

/// <summary>The event <c>turn.tool</c>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="Tool">The tool the model named.</param>
/// <param name="State"><c>started</c>, <c>done</c> or <c>failed</c>.</param>
/// <param name="Summary">For <c>started</c>: the argument that says most about the call. Text from the model; never trusted.</param>
/// <param name="Sources">For <c>done</c>: the web pages the call drew on (plan revision 76, C21); absent for any other call.</param>
/// <param name="Description">
/// For <c>started</c> (2026-12-03): what a shell call says it is for, in the model's words, one line; absent when it says nothing. A work
/// list shows it in place of the raw command, which stays in <paramref name="Summary"/>. Text from the model; never trusted.
/// </param>
public sealed record TurnToolBody(SessionId SessionId, TurnId TurnId, string Tool, string State, string Summary = "", IReadOnlyList<WebPageSource>? Sources = null, string? Description = null);

/// <summary>The event <c>resync</c>.</summary>
public sealed record ResyncBody(long Seq);

/// <summary>The response of <c>host.status</c>.</summary>
/// <param name="BuildId">The Host's build.</param>
/// <param name="Pid">The Host's process id.</param>
/// <param name="Role">The role this connection was given, which may be less than it asked for.</param>
/// <param name="Epoch">The journal writer epoch.</param>
/// <param name="Head">The journal's head sequence number.</param>
/// <param name="Sessions">How many sessions are loaded.</param>
/// <param name="Offline">Whether the Host runs with <c>AG1S_OFFLINE=1</c>.</param>
/// <param name="RoleReason">Why a connection that asked for the owner role has less (plan revision 82, C27); absent otherwise.</param>
/// <param name="JournalState">
/// Absent while the journal writes; else one of <see cref="HostJournalStates"/>: the Host cannot save anything now (audit J1,
/// J4). A client shows it until a later status has none.
/// </param>
/// <param name="JournalCode">The error code of why the journal does not write; absent while it writes.</param>
/// <param name="JournalDetail">What is wrong with the journal and what to do, for a person to read; absent while it writes.</param>
/// <param name="Setup">
/// When an owner asked for it with <c>setup: true</c>: what a client needs to choose its first screen, in one call (first-run data of
/// 2026-12-03); absent otherwise.
/// </param>
/// <param name="Sandboxes">How much room Windows has left for new sandboxes in this sign-in (2026-12-03); absent from a Host composed without it.</param>
/// <param name="PreviewAttached">Whether a desktop preview pane is attached now. A session created while this is false is not offered the preview tool, even if a pane attaches later.</param>
public sealed record HostStatusBody(string BuildId, int Pid, string Role, long Epoch, long Head, int Sessions, bool Offline, string? RoleReason = null, string? JournalState = null, string? JournalCode = null, string? JournalDetail = null, HostSetupBody? Setup = null, HostSandboxesBody? Sandboxes = null, bool PreviewAttached = false);

/// <summary>The states of <see cref="HostStatusBody.JournalState"/> (audit J1, J4).</summary>
public static class HostJournalStates
{
    /// <summary>The journal's storage failed; the Host is opening it again on a new epoch and retries until it can. History reads still work.</summary>
    public const string Recovering = "recovering";

    /// <summary>The journal failed an integrity check: history reads work, nothing can be saved until it is repaired (the detail says how).</summary>
    public const string ReadOnly = "readOnly";
}

/// <summary>Conversions between the UI bodies and the domain types they carry.</summary>
public static class UiMessages
{
    /// <summary>A session's state as the bodies spell it.</summary>
    public static string StateName(SessionState state) => state switch
    {
        SessionState.Suspended => "suspended",
        SessionState.Closed => "closed",
        _ => "active",
    };

    /// <summary>The event body for a view.</summary>
    public static ApprovalRequestedBody ToBody(SessionId sessionId, ApprovalView view) => ToBody(view) with { SessionId = sessionId };

    /// <summary>The event body of a view; a host-control view names no session.</summary>
    public static ApprovalRequestedBody ToBody(ApprovalView view) => new(
        view.ApprovalId,
        view.ActionDigest,
        view.Tool,
        view.Effect,
        [.. view.Fields.Select(static field => new ApprovalFieldBody(field.Label, field.Value, field.Detail ? true : null))],
        view.Reasons,
        view.ExpiresUtc,
        view.Tainted,
        view.Subject,
        Tier: view.Tier,
        TaintSources: view.TaintSources.Count == 0 ? null : view.TaintSources,
        Small: view.Small ? true : null);

    /// <summary>A mode as the wire spells it: <c>standard</c>, <c>full-access</c>, <c>locked-down</c>, <c>autonomous</c> or <c>read-only</c>.</summary>
    public static string ModeName(SessionMode mode) => SessionModes.WireName(mode);

    /// <summary>The view an event body carries.</summary>
    public static ApprovalView ReadView(ApprovalRequestedBody body) => new(
        body.ApprovalId,
        body.ActionDigest,
        body.Tool,
        body.Tier,
        body.Effect,
        [.. body.Fields.Select(static field => new ApprovalField(field.Label, field.Value, field.Detail == true))],
        body.Reasons,
        body.ExpiresUtc,
        body.Tainted)
    {
        Subject = body.Subject,
        Small = body.Small == true,
    };

    /// <summary>The body for a policy document.</summary>
    public static PolicyBody ToBody(PolicyDocument policy) => new(
        policy.Mode,
        [.. policy.Rules.Select(ToBody)],
        policy.Revision.ToString(),
        policy.Egress.Count == 0 ? null : [.. policy.Egress.Select(ToBody)],
        HelloRequired: policy.HelloRequired ? true : null,
        Levels: [.. SessionModes.Offered.Select(SessionModes.WireName)]);

    /// <summary>The body for an entry of the egress list.</summary>
    public static PolicyEgressBody ToBody(EgressAllowEntry entry) => new(entry.Host, EgressAllowEntry.Port, EgressAllowEntry.Scheme);

    /// <summary>The entry a body carries.</summary>
    /// <exception cref="Ag1.Domain.Errors.MalformedValueException">The body is not an entry: its host, its port or its scheme is not one an entry has.</exception>
    public static EgressAllowEntry ReadEgress(PolicyEgressBody body) => new Events.PolicyEgressData(body.Host, body.Port, body.Scheme).ToEntry();

    /// <summary>The body for a rule.</summary>
    public static PolicyRuleBody ToBody(PolicyRule rule) =>
        new(rule.Tool, [.. rule.Predicates.Select(static predicate => new PolicyPredicateBody(predicate.Argument, predicate.Kind, predicate.Value))]);

    /// <summary>The rule a body carries.</summary>
    public static PolicyRule ReadRule(PolicyRuleBody body) =>
        new(body.Tool, [.. body.Predicates.Select(static predicate => new ArgumentPredicate(predicate.Argument, predicate.Kind, predicate.Value))]);
}

/// <summary><c>host.uninstall</c>'s request (plan revision 124, H3).</summary>
/// <param name="Purge">Whether the vault's entries go too.</param>
public sealed record HostUninstallBody(bool Purge);

/// <summary>
/// What <c>host.uninstall</c> removed, each counted; without <c>purge</c>, the names of the keys it kept, never their values
/// (plan revision 130, H9: §11's EX-D3 lists what remains).
/// </summary>
/// <param name="Workspaces">The workspace grants revoked.</param>
/// <param name="Toolchains">The toolchain grants revoked.</param>
/// <param name="Profiles">The AppContainer profiles deleted.</param>
/// <param name="Credentials">The keys deleted.</param>
/// <param name="Kept">The names of the keys kept; empty with <c>purge</c>.</param>
public sealed record HostUninstallResultBody(int Workspaces, int Toolchains, int Profiles, int Credentials, IReadOnlyList<string> Kept);
