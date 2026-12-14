using System.Globalization;
using System.Text.Json.Nodes;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The invariants one compiled request of a generated session must hold (audit 2026-12-02; the I-numbers are this pass's list in the
/// report). Each returns what is wrong, so that a failing case says which invariant and where.
/// </summary>
internal static class RequestChecks
{
    /// <summary>Every invariant of <paramref name="compiled"/> in <paramref name="simulation"/>; empty when all hold.</summary>
    public static IEnumerable<string> Problems(Simulation simulation, CompiledContext compiled)
    {
        ModelRequest request = compiled.Request;
        return
        [
            .. Stored(simulation, compiled),
            .. Bound(simulation, request),
            .. Shape(request),
            .. Markers(compiled),
            .. Bound(compiled),
            .. Wires(request),
            .. Live(simulation, compiled),
            .. OffTarget(simulation, compiled),
        ];
    }

    /// <summary>
    /// I12 (2026-12-11): where the wire keeps every state in place, the fixed cost counts the live state as that wire writes it after the
    /// projection, as the OpenAI-compatible body and the exact count send it; elsewhere it counts it whole, as before.
    /// </summary>
    private static IEnumerable<string> Live(Simulation simulation, CompiledContext compiled)
    {
        ProviderProfile profile = simulation.Options.Provider;
        int? counted = compiled.Result?.Stats.LiveUnits;
        bool keeps = profile.Protocol == ProviderProtocol.OpenAiCompat && profile.KeepsHarnessStates;
        if (!keeps)
        {
            if (counted is not null)
            {
                yield return "I12: a wire that sends only the live state counts it as what changed";
            }

            yield break;
        }

        ModelRequest request = compiled.Request;
        string written = ((TailMessage)TailText.InPlace(request.Messages, TailText.LocalWholeAfter)[^1]).Text;
        string? sent = (string?)JsonNode.Parse(OpenAiRequest.Body(request, profile))!["messages"]!.AsArray()[^1]!["content"];
        if (counted != written.Length || !string.Equals(sent, written, StringComparison.Ordinal) || !Kernel.Turns.ExactCount.Text(request, profile).EndsWith("\n" + written, StringComparison.Ordinal))
        {
            yield return Say($"I12: the live state is counted at {counted} units; the wire writes {written.Length}, the body sends {sent?.Length}");
        }
    }

    /// <summary>I7 (CV-8): every message and every part of the request is a stored blob once its records are stored.</summary>
    private static IEnumerable<string> Stored(Simulation simulation, CompiledContext compiled)
    {
        foreach (byte[] blob in compiled.Pending.Blobs)
        {
            simulation.Blobs.Put(blob);
        }

        RequestParts parts = compiled.Compiled.Parts!;
        foreach ((ModelMessage message, int at) in compiled.Request.Messages.Select(static (message, at) => (message, at)))
        {
            if (!simulation.Blobs.Holds(Projected.Encode(message).Digest))
            {
                yield return Say($"I7: message {at + 1} of the request is not a stored blob");
            }
        }

        if (!simulation.Blobs.Holds(parts.Tail) || !simulation.Blobs.Holds(parts.System) || !simulation.Blobs.Holds(parts.Tools))
        {
            yield return "I7: a part of the request is not a stored blob";
        }
    }

    /// <summary>
    /// I1, I2 (V1, V6): an answer that keeps its reasoning stands after exactly the head and the messages of the request it answered,
    /// byte for byte, that request's tail included. (One that lost its reasoning may follow changed bytes.)
    /// </summary>
    private static IEnumerable<string> Bound(Simulation simulation, ModelRequest request)
    {
        // Where the provider requires earlier reasoning back, it is plain text bound to nothing, and a rebase keeps it (I25 checks it is there).
        if (WireCounter.RequiresReasoning(simulation.Options.Provider))
        {
            yield break;
        }

        for (int at = 0; at < request.Messages.Count; at++)
        {
            if (request.Messages[at] is not AssistantMessage answer || !answer.Blocks.Any(static block => block is ThinkingBlock or OpaqueBlock))
            {
                continue;
            }

            string bytes = Convert.ToBase64String(ModelCodec.EncodeMessage(answer));
            ModelRequest[] produced = [.. simulation.Answers.Where(one => string.Equals(one.Bytes, bytes, StringComparison.Ordinal)).Select(one => simulation.Answered[one.Seq])];
            int index = at;
            if (produced.Length == 0)
            {
                yield return Say($"I1: the answer at message {at + 1} keeps reasoning and is no answer that was recorded");
            }
            else if (!produced.Any(asked => asked.Messages.Count == index && string.Equals(asked.System, request.System, StringComparison.Ordinal)
                && Enumerable.Range(0, index).All(before => RequestPrefix.SameBytes(asked.Messages[before], request.Messages[before]))))
            {
                yield return Say($"I1/I2: the answer at message {at + 1} keeps its reasoning but is not preceded by exactly what it was written after");
            }
        }
    }

    /// <summary>I3 (V1): the live tail is last; every recorded tail stands right before an answer.</summary>
    private static IEnumerable<string> Shape(ModelRequest request)
    {
        if (request.Messages[^1] is not TailMessage)
        {
            yield return "I3: the request does not end with its tail";
        }

        for (int at = 0; at < request.Messages.Count - 1; at++)
        {
            if (request.Messages[at] is TailMessage && request.Messages[at + 1] is not AssistantMessage)
            {
                yield return Say($"I3: the recorded tail at message {at + 1} stands before no answer");
            }
        }
    }

    /// <summary>
    /// I8: at most one summary and one custody marker, and one catalog marker for each pruned stretch (audit 2026-12-02, V16: there was one
    /// catalog marker for all stretches), each in the projection once.
    /// </summary>
    private static IEnumerable<string> Markers(CompiledContext compiled)
    {
        IReadOnlyList<MarkerRecord> markers = compiled.Compiled.Parts!.Markers;
        if (markers.Count(static marker => marker.Kind == MarkerKind.Summary) > 1 || markers.Count(static marker => marker.Kind == MarkerKind.Custody) > 1
            || markers.Where(static marker => marker.Kind == MarkerKind.Catalog).Select(static marker => marker.BeforeSeq).Distinct().Count() != markers.Count(static marker => marker.Kind == MarkerKind.Catalog))
        {
            yield return "I8: two summary or custody markers, or two catalog markers at one place";
        }

        int shown = compiled.Request.Messages.Count(message => markers.Any(marker => marker.Digest == Projected.Encode(message).Digest));
        if (shown != markers.Count)
        {
            yield return Say($"I8: {markers.Count} markers are named and {shown} stand in the projection");
        }
    }

    /// <summary>
    /// I9 (CV-4): over the target is reported exactly by how much, of what the target measures: the whole request less what stands outside
    /// it (I13), which the scheduler reads back from the report.
    /// </summary>
    private static IEnumerable<string> Bound(CompiledContext compiled)
    {
        CompileReport report = compiled.Compiled.Compile!;
        long offTarget = compiled.Result!.Stats.OffTarget;
        if (report.OverTargetTokens != Math.Max(0, report.FixedTokens + report.TokensAfter + (report.Correction ?? 0) - offTarget - report.Target))
        {
            yield return "I9: the over-target tokens are not what the compile left over the target";
        }

        if (Kernel.Context.Working.RewriteScheduler.OffTarget(compiled.Compiled) != offTarget)
        {
            yield return Say($"I9: the report gives {Kernel.Context.Working.RewriteScheduler.OffTarget(compiled.Compiled)} tokens outside the target; the compile left {offTarget}");
        }
    }

    /// <summary>
    /// I13 (2026-12-11): where the wire keeps every state in place, what stands outside the target is exactly the states kept as that wire
    /// writes them, and the live state as written less the live state whole: the target measures the request as the wire that sends only
    /// the live state does. Elsewhere nothing stands outside it.
    /// </summary>
    private static IEnumerable<string> OffTarget(Simulation simulation, CompiledContext compiled)
    {
        ProviderProfile profile = simulation.Options.Provider;
        long offTarget = compiled.Result!.Stats.OffTarget;
        if (profile.Protocol != ProviderProtocol.OpenAiCompat || !profile.KeepsHarnessStates)
        {
            if (offTarget != 0)
            {
                yield return Say($"I13: a wire that sends only the live state leaves {offTarget} tokens outside the target");
            }

            yield break;
        }

        if (simulation.Options.CalibrateTokens)
        {
            yield break;
        }

        ModelRequest request = compiled.Request;
        IReadOnlyList<ModelMessage> written = TailText.InPlace(request.Messages, TailText.LocalWholeAfter);
        long kept = written.Take(written.Count - 1).OfType<TailMessage>().Sum(static state => Tokens(state.Text.Length));
        long head = SystemPrompt.Text.Length + System.Text.Encoding.UTF8.GetCharCount(ModelCodec.EncodeTools(request.Tools)) + (request.Instructions?.Length ?? 0);
        long live = Tokens(head + ((TailMessage)written[^1]).Text.Length) - Tokens(head + ((TailMessage)request.Messages[^1]).Text.Length);
        if (offTarget != kept + live)
        {
            yield return Say($"I13: {offTarget} tokens stand outside the target; the wire keeps states of {kept} and writes the live state {live} from whole");
        }
    }

    private static long Tokens(long units) => (units + ContextBudget.UnitsPerToken - 1) / ContextBudget.UnitsPerToken;

    /// <summary>I10 (CV-3 on both wires): every tool call is answered first thing after it, on the Anthropic and the OpenAI-compatible wire.</summary>
    private static IEnumerable<string> Wires(ModelRequest request)
    {
        JsonArray turns = JsonNode.Parse(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault))!["messages"]!.AsArray();
        for (int at = 0; at < turns.Count; at++)
        {
            string[] calls = [.. turns[at]!["content"]!.AsArray().Where(static block => Is(block, "type", "tool_use")).Select(static block => (string)block!["id"]!)];
            if (at > 0 && Is(turns[at], "role", (string?)turns[at - 1]!["role"] ?? string.Empty))
            {
                yield return Say($"I10: Anthropic turns {at} and {at + 1} have one role");
            }

            if (calls.Length == 0)
            {
                continue;
            }

            string[] answered = at + 1 < turns.Count ? [.. turns[at + 1]!["content"]!.AsArray().TakeWhile(static block => Is(block, "type", "tool_result")).Select(static block => (string)block!["tool_use_id"]!)] : [];
            if (!calls.Order(StringComparer.Ordinal).SequenceEqual(answered.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                yield return Say($"I10: Anthropic turn {at + 1} calls {string.Join(',', calls)}; the next answers {string.Join(',', answered)} first");
            }
        }

        JsonArray messages = JsonNode.Parse(OpenAiRequest.Body(request, ProviderProfile.LocalDefault))!["messages"]!.AsArray();
        for (int at = 0; at < messages.Count; at++)
        {
            if (messages[at]!["tool_calls"] is not JsonArray calls)
            {
                continue;
            }

            string[] ids = [.. calls.Select(static call => (string)call!["id"]!)];
            string[] answered = [.. messages.Skip(at + 1).TakeWhile(static message => Is(message, "role", "tool")).Select(static message => (string)message!["tool_call_id"]!)];
            if (!ids.Order(StringComparer.Ordinal).SequenceEqual(answered.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                yield return Say($"I10: OpenAI message {at + 1} calls {string.Join(',', ids)}; the messages after it answer {string.Join(',', answered)}");
            }
        }

        // Of the harness's states, a hosted OpenAI-compatible wire sends the live one only; to a server on the owner's machine every state
        // stands where it was sent (2026-12-11), whole at most once for each of the user's turns and otherwise as what changed.
        JsonArray hosted = JsonNode.Parse(OpenAiRequest.Body(request, ProviderProfile.LocalDefault with { Local = false, Private = false }))!["messages"]!.AsArray();
        int states = hosted.Count(static message => ((string?)message!["content"])?.StartsWith("<harness-state>", StringComparison.Ordinal) == true);
        if (states > 1)
        {
            yield return Say($"I11: the hosted OpenAI-compatible wire sends {states} harness states");
        }

        string[] written = [.. TailText.InPlace(request.Messages, TailText.LocalWholeAfter).OfType<TailMessage>().Select(static state => state.Text)];
        string[] users = [.. messages.Where(static message => Is(message, "role", "user") && message!["content"] is JsonValue).Select(static message => (string)message!["content"]!)];
        int found = 0;
        foreach (string text in users)
        {
            found += found < written.Length && string.Equals(text, written[found], StringComparison.Ordinal) ? 1 : 0;
        }

        if (found != written.Length)
        {
            yield return Say($"I11: the local OpenAI-compatible wire sends {found} of the {written.Length} harness states in place");
        }
    }

    private static bool Is(JsonNode? node, string member, string value) => string.Equals((string?)node![member], value, StringComparison.Ordinal);

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);


}
