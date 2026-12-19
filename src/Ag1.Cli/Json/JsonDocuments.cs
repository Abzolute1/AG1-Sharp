using Ag1.Cli.Commands;

namespace Ag1.Cli.Json;

/// <summary>
/// The documents <c>--json</c> prints (2026-12-10; the rule is <see cref="CliJson"/>'s). They are the CLI's own, not the Host's bodies, so
/// that a change to the wire does not rename what a script reads; each member's meaning is the same as in the text output.
/// </summary>
internal static class JsonDocuments
{
    /// <summary><c>ag1s session list --json</c>: the sessions, pinned ones first, as the text lists them.</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="Sessions">The sessions; empty when there are none.</param>
    internal sealed record SessionList(int Version, IReadOnlyList<Session> Sessions);

    /// <summary>One session as the list gives it.</summary>
    /// <param name="SessionId">Its id, <c>ses_...</c>.</param>
    /// <param name="WorkspaceId">Its folder's workspace id, <c>wsp_...</c>.</param>
    /// <param name="State"><c>active</c>, <c>suspended</c> or <c>closed</c>.</param>
    /// <param name="Title">Its title; absent before its first prompt.</param>
    /// <param name="Mode">Its access level, such as <c>standard</c>; absent when it follows the default.</param>
    /// <param name="Run">
    /// What it is doing: <c>idle</c>, <c>running</c>, <c>needsApproval</c>, <c>stalled</c>, <c>paused</c>, <c>pausedAtLimit</c> or
    /// <c>reviewRequired</c>; absent from an older Host.
    /// </param>
    /// <param name="Busy">True while a turn runs.</param>
    /// <param name="Asking">True while a question of it waits for an answer.</param>
    /// <param name="Pinned">True when pinned.</param>
    /// <param name="Archived">True when archived (listed with <c>--all</c>).</param>
    /// <param name="Tainted">True when it has read content from outside its folder.</param>
    /// <param name="LastActivityUtc">When its last event happened.</param>
    /// <param name="Goal">Its goal's state; absent when it has no goal.</param>
    /// <param name="Line">The line the text output prints for it.</param>
    /// <param name="Waiting">
    /// What of it waits for the owner's answer (2026-12-11): <c>plan</c>, <c>approval</c>, <c>planOffer</c> or <c>decision</c>; absent when
    /// nothing waits, or from an older Host.
    /// </param>
    /// <param name="WaitingFor">With <paramref name="Waiting"/>: the plan's title, the tool asked about, or the offer's question.</param>
    internal sealed record Session(
        string SessionId,
        string WorkspaceId,
        string State,
        string? Title,
        string? Mode,
        string? Run,
        bool Busy,
        bool Asking,
        bool Pinned,
        bool Archived,
        bool Tainted,
        DateTimeOffset? LastActivityUtc,
        GoalState? Goal,
        string Line,
        string? Waiting = null,
        string? WaitingFor = null);

    /// <summary>A goal's state.</summary>
    /// <param name="Phase">
    /// The goal's phase as the Host names it: <c>planning</c>, <c>planSubmitted</c>, <c>executing</c>, <c>verifying</c>,
    /// <c>committing</c>, <c>reviewRequired</c>, <c>stalled</c>, <c>completed</c> or <c>abandoned</c>.
    /// </param>
    /// <param name="State">
    /// The state in one word, what the text's words say: <c>planning</c>, <c>planWaitsForApproval</c>, <c>working</c>,
    /// <c>workingNoTurn</c>, <c>checking</c>, <c>completing</c>, <c>waitingForReview</c>, <c>stalled</c>, <c>paused</c>,
    /// <c>pausedAtLimit</c>, <c>completed</c> or <c>abandoned</c>.
    /// </param>
    /// <param name="Words">The state in words, with the command that answers or continues it, as the text prints it.</param>
    /// <param name="StallReason">A stalled goal's reason: <c>noProgress</c>, <c>repetition</c>, <c>budgetExhausted</c>, <c>usageUnresolved</c> or <c>paused</c>.</param>
    internal sealed record GoalState(string Phase, string State, string Words, string? StallReason);

    /// <summary><c>ag1s session read --json</c>: the session and its latest turns, oldest first.</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="Session">The session as the list gives it; absent when the list does not hold it.</param>
    /// <param name="Turns">The turns.</param>
    /// <param name="EarlierBefore">When earlier turns exist, the value of <c>--before</c> that reads them; absent otherwise.</param>
    internal sealed record SessionRead(int Version, Session? Session, IReadOnlyList<Turn> Turns, long? EarlierBefore);

    /// <summary>One turn.</summary>
    /// <param name="TurnId">Its id, <c>trn_...</c>.</param>
    /// <param name="Seq">The journal sequence number of its start.</param>
    /// <param name="StartedUtc">When it started.</param>
    /// <param name="Outcome">How it ended, in camel case (<c>endTurn</c>, <c>cancelled</c>, <c>failed</c>, ...); absent while it is open.</param>
    /// <param name="DurationMs">From its start to its end; absent while it is open.</param>
    /// <param name="GoalTurn">Its number among its goal's turns; absent for a turn outside a goal.</param>
    /// <param name="Prompt">The prompt.</param>
    /// <param name="PromptCut">True when the Host cut the prompt.</param>
    /// <param name="Answers">The model's answers, one per request.</param>
    /// <param name="Offer">The decision card's offer made when the turn ended (2026-12-11); absent when none was.</param>
    internal sealed record Turn(string TurnId, long Seq, DateTimeOffset? StartedUtc, string? Outcome, long? DurationMs, int? GoalTurn, string Prompt, bool PromptCut, IReadOnlyList<Answer> Answers, Offer? Offer = null);

    /// <summary>The replies offered for a question that ended a turn (the decision card), and how the owner answered them.</summary>
    /// <param name="Question">The question.</param>
    /// <param name="Explanation">What each reply leads to.</param>
    /// <param name="Replies">The replies, the recommended one first.</param>
    /// <param name="State">
    /// <c>open</c> while the owner has sent nothing since; <c>chosen</c> when they pressed a reply; <c>replied</c> when they wrote their own
    /// message, whatever its words.
    /// </param>
    /// <param name="ChosenReply">The number, from 1, of the reply pressed; absent unless <paramref name="State"/> is <c>chosen</c>.</param>
    internal sealed record Offer(string Question, string Explanation, IReadOnlyList<string> Replies, string State, int? ChosenReply);

    /// <summary>One model request's answer.</summary>
    /// <param name="Request">The request's number within its turn, from 1.</param>
    /// <param name="Text">The answer's words.</param>
    /// <param name="TextCut">True when the Host cut them.</param>
    /// <param name="Reasoning">Its reasoning, when the model showed any.</param>
    /// <param name="ReasoningCut">True when the Host cut the reasoning.</param>
    /// <param name="Stop">Why the answer ended, in camel case: <c>endTurn</c>, <c>toolUse</c>, <c>maxTokens</c>, ...</param>
    /// <param name="InputTokens">The request's input tokens.</param>
    /// <param name="OutputTokens">The answer's output tokens.</param>
    /// <param name="DurationMs">The request's time.</param>
    /// <param name="Calls">Its tool calls.</param>
    /// <param name="Steering">An owner's update after this answer and all its calls, absent when none.</param>
    internal sealed record Answer(int Request, string Text, bool TextCut, string Reasoning, bool ReasoningCut, string Stop, int InputTokens, int OutputTokens, long DurationMs, IReadOnlyList<Call> Calls, string? Steering = null);

    /// <summary>One tool call.</summary>
    /// <param name="CallId">The model's id of the call.</param>
    /// <param name="Tool">The tool.</param>
    /// <param name="Summary">The call in a few words.</param>
    /// <param name="Arguments">The arguments, as JSON text.</param>
    /// <param name="Outcome">How it ended: <c>done</c>, <c>failed</c>, <c>denied</c>, <c>cancelled</c>, <c>pending</c>, ...</param>
    /// <param name="Detail">What its end said, when anything.</param>
    /// <param name="Level">What it amounted to for the reader: <c>complete</c>, <c>notice</c>, <c>unreachable</c>, <c>failure</c>, ...; absent from an older Host.</param>
    /// <param name="ErrorCode">A failed call's code, <c>AG1-...</c>; absent otherwise.</param>
    /// <param name="FullRights">True when the sandbox blocked it and what is shown is its run again with the user's full rights.</param>
    /// <param name="DurationMs">How long it ran; absent when it never ran.</param>
    /// <param name="Result">Its result, with <c>--results</c>; absent otherwise and for a call without one.</param>
    internal sealed record Call(string CallId, string Tool, string Summary, string Arguments, string Outcome, string? Detail, string? Level, string? ErrorCode, bool FullRights, long? DurationMs, Result? Result);

    /// <summary>
    /// A call's result: the tool's recorded data as the Host keeps it, JSON text for the harness's own tools. Whole when it is short, else its
    /// first and last characters with the count of those cut between them.
    /// </summary>
    /// <param name="Length">Its length in characters.</param>
    /// <param name="Text">All of it, when it is short enough to give whole; absent otherwise.</param>
    /// <param name="Head">Its first characters, when it is not given whole.</param>
    /// <param name="Tail">Its last characters, when it is not given whole.</param>
    /// <param name="CutCharacters">The characters between <paramref name="Head"/> and <paramref name="Tail"/>, when it is not given whole.</param>
    internal sealed record Result(int Length, string? Text, string? Head, string? Tail, int? CutCharacters);

    /// <summary><c>ag1s session read --result &lt;call-id&gt; --json</c>: one call's result, whole.</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="SessionId">The session.</param>
    /// <param name="TurnId">The call's turn.</param>
    /// <param name="Request">The call's request within the turn.</param>
    /// <param name="CallId">The model's id of the call.</param>
    /// <param name="Tool">The tool.</param>
    /// <param name="Outcome">How it ended.</param>
    /// <param name="Detail">What its end said, when anything.</param>
    /// <param name="Length">The result's length in characters.</param>
    /// <param name="Text">The result: all of it, or its first <c>1,048,576</c> characters when <paramref name="Whole"/> is false.</param>
    /// <param name="Whole">True when <paramref name="Text"/> is all of it.</param>
    internal sealed record CallResult(int Version, string SessionId, string TurnId, int Request, string CallId, string Tool, string Outcome, string? Detail, int Length, string Text, bool Whole);

    /// <summary><c>ag1s session timeline --json</c>: the timeline (<see cref="TimelineBody"/>), with the version first.</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="SessionId">The session.</param>
    /// <param name="FirstUtc">The time of the first entry; absent with none.</param>
    /// <param name="LastUtc">The time of the last entry; absent with none.</param>
    /// <param name="Entries">The entries, in journal order.</param>
    /// <param name="Totals">What they add up to.</param>
    internal sealed record Timeline(int Version, string SessionId, DateTimeOffset? FirstUtc, DateTimeOffset? LastUtc, IReadOnlyList<TimelineEntryBody> Entries, TimelineTotalsBody Totals);

    /// <summary><c>ag1s usage --json</c>: everything the table can show, by session, day and model at once (<c>--by</c> changes nothing).</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="Since">The first day counted, <c>yyyy-MM-dd</c>.</param>
    /// <param name="Until">The last day counted.</param>
    /// <param name="Total">All of it.</param>
    /// <param name="Sessions">By session, each with its own requests and its subagents'.</param>
    /// <param name="Days">By day.</param>
    /// <param name="Models">By model.</param>
    /// <param name="Limits">The spend limits and what today has cost.</param>
    internal sealed record Usage(int Version, string Since, string Until, UsageTotal Total, IReadOnlyList<UsageSession> Sessions, IReadOnlyList<UsageDay> Days, IReadOnlyList<UsageModel> Models, UsageLimits Limits);

    /// <summary>What some requests used and cost.</summary>
    /// <param name="Requests">The requests.</param>
    /// <param name="FreshInput">Input tokens neither read from nor written to the cache.</param>
    /// <param name="CacheRead">Input tokens read from the cache.</param>
    /// <param name="CacheWrite">Input tokens written to the cache.</param>
    /// <param name="Output">Output tokens, reasoning included.</param>
    /// <param name="Reasoning">The reasoning among them.</param>
    /// <param name="Costs">The cost in each currency, of the priced requests.</param>
    /// <param name="Unpriced">Requests to a model with no known price, whose cost is not counted.</param>
    /// <param name="Free">Requests that cost nothing.</param>
    /// <param name="AtMost">True when a cost includes a peak rate the provider may not have charged.</param>
    internal sealed record UsageTotal(long Requests, long FreshInput, long CacheRead, long CacheWrite, long Output, long Reasoning, IReadOnlyList<Cost> Costs, long Unpriced, long Free, bool AtMost);

    /// <summary>A cost, exactly: a decimal amount and whole millionths of a millionth of the currency.</summary>
    /// <param name="Currency">The currency, such as <c>USD</c>.</param>
    /// <param name="Amount">The amount as a decimal string.</param>
    /// <param name="Picos">The amount in millionths of a millionth.</param>
    internal sealed record Cost(string Currency, string Amount, long Picos);

    /// <summary>One session's usage.</summary>
    /// <param name="SessionId">The session.</param>
    /// <param name="Total">Its requests and its subagents' together.</param>
    /// <param name="Own">Its own requests.</param>
    /// <param name="Subagents">Each subagent's.</param>
    internal sealed record UsageSession(string SessionId, UsageTotal Total, UsageTotal Own, IReadOnlyList<UsageSubagent> Subagents);

    /// <summary>One subagent's usage.</summary>
    /// <param name="SessionId">The subagent's session.</param>
    /// <param name="Total">Its requests.</param>
    internal sealed record UsageSubagent(string SessionId, UsageTotal Total);

    /// <summary>One day's usage.</summary>
    /// <param name="Day">The day, <c>yyyy-MM-dd</c>.</param>
    /// <param name="Total">Its requests.</param>
    internal sealed record UsageDay(string Day, UsageTotal Total);

    /// <summary>One model's usage.</summary>
    /// <param name="Provider">The provider's id.</param>
    /// <param name="Model">The model's id.</param>
    /// <param name="Total">Its requests.</param>
    internal sealed record UsageModel(string Provider, string Model, UsageTotal Total);

    /// <summary>The spend limits.</summary>
    /// <param name="Currency">Their currency.</param>
    /// <param name="Session">The most one session may spend, as a decimal string; absent with no such limit.</param>
    /// <param name="Day">The most every session together may spend in a day; absent with no such limit.</param>
    /// <param name="SpentToday">What today has cost.</param>
    /// <param name="UnpricedToday">Today's requests with no known price.</param>
    internal sealed record UsageLimits(string Currency, string? Session, string? Day, Cost SpentToday, long UnpricedToday);

    /// <summary><c>ag1s context explain --json</c>: what the context compiler did for the session's requests.</summary>
    /// <param name="Version">Always <see cref="CliJson.Version"/>.</param>
    /// <param name="SessionId">The session.</param>
    /// <param name="Requests">Every request, numbered from 1 in compile order; with <c>--request</c>, that one alone.</param>
    /// <param name="Compactions">The compactions activated, with the request after which each came; absent with <c>--request</c>.</param>
    /// <param name="Made">With <c>--request</c>, the ledger entries that request made; absent otherwise.</param>
    /// <param name="Ledger">The ledger as it stands, or after the one request with <c>--request</c>: each reduced message's rung.</param>
    internal sealed record ContextExplain(int Version, string SessionId, IReadOnlyList<CompiledRequest> Requests, IReadOnlyList<Compaction>? Compactions, IReadOnlyList<LedgerEntry>? Made, IReadOnlyList<LedgerEntry> Ledger);

    /// <summary>One compiled request.</summary>
    /// <param name="Number">Its number across the session, from 1.</param>
    /// <param name="TurnId">Its turn.</param>
    /// <param name="Request">Its number within the turn.</param>
    /// <param name="Report">What the compiler recorded; absent for a request compiled before journal schema 4.</param>
    /// <param name="RebaseReason">Why it was a rebase, as its <c>context.rebased</c> says (<c>pressure</c>, <c>configurationChanged</c>, ...); absent when it was none or none says.</param>
    /// <param name="Instructions">The project's instructions it was sent with; absent without them.</param>
    internal sealed record CompiledRequest(int Number, string TurnId, int Request, CompileFigures? Report, string? RebaseReason, Instructions? Instructions);

    /// <summary>A request's compile figures, in estimated tokens unless named otherwise; the text's columns, by name.</summary>
    /// <param name="TokensBefore">The history before the compile.</param>
    /// <param name="TokensAfter">The history after it.</param>
    /// <param name="Target">The target T.</param>
    /// <param name="LowWater">The low water L.</param>
    /// <param name="FixedTokens">The fixed part F.</param>
    /// <param name="ProtectedMessages">Messages protected from reduction.</param>
    /// <param name="LeasedTokens">Leased tokens.</param>
    /// <param name="ResidentStubTokens">Tokens of stubs resident in the history.</param>
    /// <param name="Headroom">The headroom.</param>
    /// <param name="OverTargetTokens">The tokens over the target.</param>
    /// <param name="UnchangedPrefix">Messages unchanged from the previous request.</param>
    /// <param name="Rebase">True when the request was a rebase.</param>
    /// <param name="AtRung">How many messages stand at each rung above verbatim.</param>
    internal sealed record CompileFigures(
        long TokensBefore,
        long TokensAfter,
        long Target,
        long LowWater,
        long FixedTokens,
        int ProtectedMessages,
        long LeasedTokens,
        long ResidentStubTokens,
        long Headroom,
        long OverTargetTokens,
        int UnchangedPrefix,
        bool Rebase,
        Rungs AtRung);

    /// <summary>Messages by rung: R1 to R7.</summary>
    /// <param name="ResultStub">R1.</param>
    /// <param name="PayloadStub">R2.</param>
    /// <param name="ThinkingDropped">R3.</param>
    /// <param name="MetadataEvicted">R4.</param>
    /// <param name="RoundPruned">R5.</param>
    /// <param name="SegmentArchived">R6.</param>
    /// <param name="Summarised">R7.</param>
    internal sealed record Rungs(int ResultStub, int PayloadStub, int ThinkingDropped, int MetadataEvicted, int RoundPruned, int SegmentArchived, int Summarised);

    /// <summary>The project's instructions a request was sent with.</summary>
    /// <param name="File">The file.</param>
    /// <param name="Bytes">Its size.</param>
    /// <param name="Cut">True when only its first lines were sent.</param>
    /// <param name="Digest">The stored text's digest, <c>sha256:...</c>.</param>
    internal sealed record Instructions(string File, long Bytes, bool Cut, string Digest);

    /// <summary>A compaction activated.</summary>
    /// <param name="CompactionId">Its id.</param>
    /// <param name="AfterRequest">The number of the last request compiled before it; 0 before the first.</param>
    /// <param name="CutSeq">Messages up to this one were summarised.</param>
    /// <param name="KeptFromSeq">Messages from this one were kept.</param>
    /// <param name="SummaryRef">The summary's artifact.</param>
    internal sealed record Compaction(string CompactionId, int AfterRequest, long CutSeq, long KeptFromSeq, string SummaryRef);

    /// <summary>One message's reduction.</summary>
    /// <param name="MessageSeq">The message.</param>
    /// <param name="Rung">Its rung: <c>resultStub</c>, <c>payloadStub</c>, <c>thinkingDropped</c>, <c>metadataEvicted</c>, <c>roundPruned</c>, <c>segmentArchived</c> or <c>summarised</c>.</param>
    /// <param name="StubDigest">The stub's digest, when it has a form.</param>
    /// <param name="ArtifactId">The artifact that keeps what was reduced, when one does.</param>
    internal sealed record LedgerEntry(long MessageSeq, string Rung, string? StubDigest, string? ArtifactId);
}
