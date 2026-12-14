using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>plan.read</c> (plan revision 81, design notes C26): one plan of a session, from its
/// <c>goal.plan_submitted</c> in the session's stream and the blob it names, which holds the plan's canonical arguments as
/// the approver was shown them; its state from the <c>plan.accepted</c> or <c>plan.rejected</c> that follows; and, once accepted, the
/// text of its latest <c>plan.revised</c> with its version and reason, and the last <c>plan.step_checked</c> of each step
/// (2026-12-11). It writes nothing, and decides nothing.
/// </summary>
internal sealed class PlanReader(JournalReader reader, IBlobStore blobs)
{
    private static readonly string[] Types = [EventTypes.GoalPlanSubmitted, EventTypes.PlanAccepted, EventTypes.PlanRejected, EventTypes.PlanRevised, EventTypes.PlanStepChecked];

    /// <summary>The plan's text and state.</summary>
    /// <exception cref="Ag1Exception">The session does not exist, or holds no such plan.</exception>
    public async Task<PlanBody> ReadAsync(PlanReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        Sha256Digest? digest = null;
        (string State, string? Reason) state = (PlanStates.Submitted, null);
        PlanRevised? latest = null;
        var checks = new List<(string Step, bool Passed)>();

        // Only the plan's own event types are read, filtered by the journal (audit 2026-12-02, J3).
        foreach (JournalEvent stored in await StreamOfTypes.ReadAsync(reader, StreamId.ForSession(read.SessionId), Types, cancellationToken).ConfigureAwait(false))
        {
            switch (EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span))
            {
                case GoalPlanSubmitted submitted when submitted.PlanId == read.PlanId:
                    digest = submitted.PlanDigest;
                    break;
                case PlanAccepted accepted when accepted.PlanId == read.PlanId:
                    state = (PlanStates.Accepted, null);
                    break;
                case PlanRejected rejected when rejected.PlanId == read.PlanId:
                    state = (PlanStates.Rejected, rejected.Reason is null ? null : TaskReader.Cut(rejected.Reason));
                    break;
                case PlanRevised revised when revised.PlanId == read.PlanId:
                    latest = revised;
                    break;
                case PlanStepChecked check when check.PlanId == read.PlanId:
                    // A step whose check ran again moves to the end: the list is in the order the checks last ran.
                    _ = checks.RemoveAll(ran => string.Equals(ran.Step, check.Step, StringComparison.Ordinal));
                    checks.Add((check.Step, check.Passed));
                    break;
            }
        }

        if (digest is not { } found)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Plan {TypedId.Format(read.PlanId)} is not a plan of session {read.SessionId}.");
        }

        byte[] text = latest is null ? await ReadBlobAsync(found, cancellationToken).ConfigureAwait(false) : System.Text.Encoding.UTF8.GetBytes(latest.Plan);
        return Of(read.PlanId, text, state.State, state.Reason) with
        {
            Version = latest?.Version,
            Revised = latest is null ? null : TaskReader.Cut(latest.Reason),
            Checks = checks.Count == 0 ? null : [.. checks.Take(PlanLimits.MaxSteps).Select(static check => check.Step + (check.Passed ? ": passed" : ": failed"))],
        };
    }

    /// <summary>A plan's body from its canonical arguments; every text cut, every list at the tool's own bound.</summary>
    internal static PlanBody Of(PlanId plan, byte[] arguments, string state, string? reason)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        JsonElement root = document.RootElement;
        string title = root.TryGetProperty("title", out JsonElement named) && named.ValueKind == JsonValueKind.String ? TaskReader.Cut(named.GetString()!) : string.Empty;
        IReadOnlyList<string> decisions = root.TryGetProperty("decisions", out JsonElement shared) && shared.ValueKind == JsonValueKind.Array
            ? [.. shared.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.Object).Take(PlanLimits.MaxNotes).Select(static item => TaskReader.Cut(Text(item, "id") + ": " + Text(item, "text")))]
            : [];
        bool drafted = root.TryGetProperty("decisions", out _);
        return new PlanBody(plan, title, Steps(root), List(root, "risks", PlanLimits.MaxNotes), List(root, "verification", PlanLimits.MaxNotes), state, reason, drafted ? decisions : null);
    }

    /// <summary>
    /// The steps as lines (2026-12-10): a step of text as it is; a drafted step as <c>S1: text</c>, then what it produces, its check,
    /// what it is after and where the specification says so, each on a line of its own.
    /// </summary>
    private static IReadOnlyList<string> Steps(JsonElement root) =>
        root.TryGetProperty("steps", out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Take(PlanLimits.MaxSteps).Select(static item => item.ValueKind switch
            {
                JsonValueKind.String => TaskReader.Cut(item.GetString()!),
                JsonValueKind.Object => TaskReader.Cut(Step(item)),
                _ => string.Empty,
            }).Where(static step => step.Length > 0)]
            : [];

    private static string Step(JsonElement step)
    {
        var text = new System.Text.StringBuilder(Text(step, "id")).Append(": ").Append(Text(step, "text"));
        foreach (string name in (string[])["produces", "exports", "after", "spec"])
        {
            if (step.TryGetProperty(name, out JsonElement values) && values.ValueKind == JsonValueKind.Array && values.GetArrayLength() > 0)
            {
                text.Append('\n').Append(name).Append(": ").Append(string.Join(", ", values.EnumerateArray().Select(static value => value.GetString())));
            }
        }

        foreach (string name in (string[])["check", "expect", "verifier", "group", "cancelled"])
        {
            if (Text(step, name) is { Length: > 0 } value)
            {
                text.Append('\n').Append(name).Append(": ").Append(value);
            }
        }

        return text.ToString();
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static IReadOnlyList<string> List(JsonElement root, string name, int max) =>
        root.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.String).Take(max).Select(static item => TaskReader.Cut(item.GetString()!))]
            : [];

    private async Task<byte[]> ReadBlobAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        Stream content = await blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }
}
