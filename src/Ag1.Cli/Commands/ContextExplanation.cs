using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// What <c>ag1s context explain</c> prints (design spec §7.12.7; plan revision 55, E1): from a session's events as the
/// journal holds them, each request's statistics and the reduction ledger. Requests are numbered across the session,
/// from 1, in the order of their <c>context.compiled</c>; each row names its turn and its number within the turn.
/// </summary>
internal static class ContextExplanation
{
    private const string NotRecorded = "statistics not recorded (compiled before journal schema 4)";

    /// <summary>The requests of the session, in order.</summary>
    public static IReadOnlyList<ContextCompiled> Requests(IReadOnlyList<JournalEventBody> events) =>
        [.. events.Where(static one => one.Type is EventTypes.ContextCompiled).Select(static one => Read<ContextCompiled>(one))];

    /// <summary>One row per request, the compactions where they happened, then the ledger as it stands.</summary>
    public static string All(SessionId session, IReadOnlyList<JournalEventBody> events)
    {
        var text = new StringBuilder();
        int count = Requests(events).Count;
        text.Append(CultureInfo.InvariantCulture, $"session {session}: {count} request{(count == 1 ? string.Empty : "s")}\n");
        text.Append("#  turn/request  tokens before>after  T  L  F  protected  leased  stubs  headroom  over  prefix  rebase  at rung\n");
        int number = 0;
        InstructionsRecord? instructions = null;
        foreach (JournalEventBody one in events)
        {
            if (one.Type is EventTypes.ContextCompiled)
            {
                ContextCompiled compiled = Read<ContextCompiled>(one);
                if (compiled.Parts?.Instructions != instructions)
                {
                    // The project's instructions the requests from here on were sent with (2026-12-10): each change is a line of its own.
                    instructions = compiled.Parts?.Instructions;
                    text.Append("project instructions from here on: ").Append(Instructions(instructions)).Append('\n');
                }

                text.Append(CultureInfo.InvariantCulture, $"{++number}  {compiled.TurnId}/{compiled.Request}  ").Append(Row(compiled, Rebased(events, compiled))).Append('\n');
            }
            else if (one.Type is EventTypes.CompactionActivated)
            {
                CompactionActivated activated = Read<CompactionActivated>(one);
                text.Append(CultureInfo.InvariantCulture, $"compaction {activated.CompactionId}: messages up to {activated.CutSeq} summarised in {activated.SummaryRef}, kept from {activated.KeptFromSeq}\n");
            }
        }

        return text.Append(Ledger("ledger", events.Count, events)).ToString();
    }

    /// <summary>Request <paramref name="number"/> (from 1): its statistics, the ledger entries it made, and the ledger after it.</summary>
    public static string One(SessionId session, int number, IReadOnlyList<JournalEventBody> events)
    {
        int at = events.Select((one, index) => (one, index)).Where(static pair => pair.one.Type is EventTypes.ContextCompiled).ElementAt(number - 1).index;
        ContextCompiled compiled = Read<ContextCompiled>(events[at]);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"request {number} of session {session}: turn {compiled.TurnId}, request {compiled.Request} of the turn\n");
        if (compiled.Compile is not { } report)
        {
            text.Append(NotRecorded).Append('\n');
        }
        else
        {
            string? reason = Rebased(events, compiled);
            text.Append(CultureInfo.InvariantCulture, $"tokens before: {report.TokensBefore}\ntokens after: {report.TokensAfter}\ntarget T: {report.Target}\nlow water L: {report.LowWater}\nfixed F: {report.FixedTokens}\n");
            text.Append(CultureInfo.InvariantCulture, $"protected messages: {report.ProtectedMessages}\nleased tokens: {report.LeasedTokens}\nresident stub tokens: {report.ResidentStubTokens}\n");
            text.Append(CultureInfo.InvariantCulture, $"headroom: {report.Headroom}\nover target: {report.OverTargetTokens}\nunchanged prefix: {report.UnchangedPrefix} messages\n");
            text.Append("rebase: ").Append(report.Rebase || reason is not null ? "yes" + (reason is null ? string.Empty : " (" + reason + ")") : "no").Append('\n');
            text.Append("at rung: ").Append(Rungs(report.AtRung)).Append('\n');
        }

        text.Append("project instructions: ").Append(Instructions(compiled.Parts?.Instructions)).Append('\n');

        IReadOnlyList<ReducedMessage> made = [.. events.Take(at).Where(static one => one.Type is EventTypes.ContextReduced).Select(static one => Read<ContextReduced>(one))
            .Where(reduced => reduced.TurnId == compiled.TurnId && reduced.Request == compiled.Request).SelectMany(static reduced => reduced.Entries)];
        text.Append(CultureInfo.InvariantCulture, $"ledger entries of this request: {made.Count}\n");
        foreach (ReducedMessage entry in made)
        {
            text.Append("  ").Append(Entry(entry)).Append('\n');
        }

        return text.Append(Ledger("ledger after this request", at + 1, events)).ToString();
    }

    /// <summary>
    /// <c>--json</c> (2026-12-10): every request, the compactions after the request each came, and the ledger as it stands; or, with
    /// <paramref name="request"/>, that request alone, the ledger entries it made and the ledger after it. The figures are the text's.
    /// </summary>
    public static Json.JsonDocuments.ContextExplain Document(SessionId session, int? request, IReadOnlyList<JournalEventBody> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var requests = new List<Json.JsonDocuments.CompiledRequest>();
        var compactions = new List<Json.JsonDocuments.Compaction>();
        int upTo = events.Count;
        IReadOnlyList<Json.JsonDocuments.LedgerEntry>? made = null;
        for (int at = 0; at < events.Count; at++)
        {
            JournalEventBody one = events[at];
            if (one.Type is EventTypes.CompactionActivated && request is null)
            {
                CompactionActivated activated = Read<CompactionActivated>(one);
                compactions.Add(new Json.JsonDocuments.Compaction(activated.CompactionId.ToString(), requests.Count, activated.CutSeq, activated.KeptFromSeq, activated.SummaryRef.ToString()));
                continue;
            }

            if (one.Type is not EventTypes.ContextCompiled)
            {
                continue;
            }

            ContextCompiled compiled = Read<ContextCompiled>(one);
            int number = requests.Count + 1;
            var row = new Json.JsonDocuments.CompiledRequest(number, compiled.TurnId.ToString(), compiled.Request, Figures(compiled.Compile), ReasonOfRebase(events, compiled), Instructed(compiled.Parts?.Instructions));
            if (request is null)
            {
                requests.Add(row);
                continue;
            }

            if (number < request)
            {
                requests.Add(row);
                continue;
            }

            requests.Clear();
            requests.Add(row);
            upTo = at + 1;
            made = [.. events.Take(at).Where(static one => one.Type is EventTypes.ContextReduced).Select(static one => Read<ContextReduced>(one))
                .Where(reduced => reduced.TurnId == compiled.TurnId && reduced.Request == compiled.Request).SelectMany(static reduced => reduced.Entries).Select(LedgerOf)];
            break;
        }

        var current = new SortedDictionary<long, ReducedMessage>();
        foreach (ReducedMessage entry in events.Take(upTo).Where(static one => one.Type is EventTypes.ContextReduced).SelectMany(static one => Read<ContextReduced>(one).Entries))
        {
            current[entry.MessageSeq] = entry;
        }

        return new Json.JsonDocuments.ContextExplain(Json.CliJson.Version, session.ToString(), requests, request is null ? compactions : null, made, [.. current.Values.Select(LedgerOf)]);
    }

    private static Json.JsonDocuments.CompileFigures? Figures(CompileReport? report) => report is null
        ? null
        : new Json.JsonDocuments.CompileFigures(
            report.TokensBefore, report.TokensAfter, report.Target, report.LowWater, report.FixedTokens, report.ProtectedMessages, report.LeasedTokens,
            report.ResidentStubTokens, report.Headroom, report.OverTargetTokens, report.UnchangedPrefix, report.Rebase,
            new Json.JsonDocuments.Rungs(report.AtRung.ResultStub, report.AtRung.PayloadStub, report.AtRung.ThinkingDropped, report.AtRung.MetadataEvicted, report.AtRung.RoundPruned, report.AtRung.SegmentArchived, report.AtRung.Summarised));

    private static Json.JsonDocuments.Instructions? Instructed(InstructionsRecord? instructions) =>
        instructions is null ? null : new Json.JsonDocuments.Instructions(instructions.File, instructions.Bytes, instructions.Cut, instructions.Digest.ToString());

    private static string? ReasonOfRebase(IReadOnlyList<JournalEventBody> events, ContextCompiled compiled) => events
        .Where(static one => one.Type is EventTypes.ContextRebased)
        .Select(static one => Read<ContextRebased>(one))
        .Where(rebased => rebased.TurnId == compiled.TurnId && rebased.Request == compiled.Request)
        .Select(static rebased => Timeline.Camel(rebased.Reason.ToString()))
        .FirstOrDefault();

    private static Json.JsonDocuments.LedgerEntry LedgerOf(ReducedMessage entry) =>
        new(entry.MessageSeq, Timeline.Camel(entry.Rung.ToString()), entry.StubDigest?.ToString(), entry.ArtifactId?.ToString());

    private static string Row(ContextCompiled compiled, string? reason) => compiled.Compile is not { } report
        ? NotRecorded
        : string.Create(CultureInfo.InvariantCulture, $"{report.TokensBefore}>{report.TokensAfter}  {report.Target}  {report.LowWater}  {report.FixedTokens}  {report.ProtectedMessages}  {report.LeasedTokens}  {report.ResidentStubTokens}  {report.Headroom}  {report.OverTargetTokens}  {report.UnchangedPrefix}  {(report.Rebase || reason is not null ? reason ?? "yes" : "no")}  {Rungs(report.AtRung)}");

    /// <summary>The project's instructions a request was sent with: the file, its size, and the stored text's digest; "none" without them.</summary>
    private static string Instructions(InstructionsRecord? instructions) => instructions is null
        ? "none"
        : string.Create(CultureInfo.InvariantCulture, $"{instructions.File}, {instructions.Bytes} bytes{(instructions.Cut ? ", cut" : string.Empty)}, text {instructions.Digest.ToString()[..19]}");

    /// <summary>Why the request was a rebase, as its <c>context.rebased</c> says; null when it has none.</summary>
    private static string? Rebased(IReadOnlyList<JournalEventBody> events, ContextCompiled compiled) => events
        .Where(static one => one.Type is EventTypes.ContextRebased)
        .Select(static one => Read<ContextRebased>(one))
        .Where(rebased => rebased.TurnId == compiled.TurnId && rebased.Request == compiled.Request)
        .Select(static rebased => rebased.Reason switch
        {
            RebaseReason.Pressure => "pressure",
            RebaseReason.ConfigurationChanged => "configuration changed",
            RebaseReason.Resumed => "resumed",
            _ => rebased.Reason.ToString(),
        })
        .FirstOrDefault();

    /// <summary>Each message's rung as the first <paramref name="upTo"/> events leave it, in message order.</summary>
    private static string Ledger(string title, int upTo, IReadOnlyList<JournalEventBody> events)
    {
        var current = new SortedDictionary<long, ReducedMessage>();
        foreach (ReducedMessage entry in events.Take(upTo).Where(static one => one.Type is EventTypes.ContextReduced).SelectMany(static one => Read<ContextReduced>(one).Entries))
        {
            current[entry.MessageSeq] = entry;
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{title}: {current.Count} message{(current.Count == 1 ? string.Empty : "s")} reduced\n");
        foreach (ReducedMessage entry in current.Values)
        {
            text.Append("  ").Append(Entry(entry)).Append('\n');
        }

        return text.ToString();
    }

    private static string Entry(ReducedMessage entry) => string.Create(
        CultureInfo.InvariantCulture,
        $"message {entry.MessageSeq}: {entry.Rung}{(entry.StubDigest is { } form ? ", form " + form.ToString()[..Math.Min(12, form.ToString().Length)] : ", no form")}{(entry.ArtifactId is { } artifact ? ", artifact " + artifact : string.Empty)}");

    private static string Rungs(RungCounts at)
    {
        (string Name, int Count)[] rungs =
        [
            ("R1", at.ResultStub), ("R2", at.PayloadStub), ("R3", at.ThinkingDropped), ("R4", at.MetadataEvicted),
            ("R5", at.RoundPruned), ("R6", at.SegmentArchived), ("R7", at.Summarised),
        ];
        string shown = string.Join(' ', rungs.Where(static rung => rung.Count > 0).Select(static rung => string.Create(CultureInfo.InvariantCulture, $"{rung.Name}={rung.Count}")));
        return shown.Length == 0 ? "-" : shown;
    }

    /// <summary>An event as the registry decodes it for its type and schema version.</summary>
    private static T Read<T>(JournalEventBody one)
        where T : EventPayload => SessionEvents.Read<T>(one);
}
