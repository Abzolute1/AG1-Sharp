using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The invariants of context virtualization pass 2A (audit 2026-12-02, V8, X4, V16 and the reasoning a provider requires back), checked on
/// every request of a generated session: I23 the estimate counts what the wire sends; I24 every message not sent as written can be read back
/// byte for byte through an artifact the request names; I25 a provider that requires earlier reasoning gets it; I26 a catalog marker's text
/// never changes where it stands. Each returns what is wrong, so a failing case says which invariant and where.
/// </summary>
internal static partial class PassTwoChecks
{
    /// <summary>
    /// I23 (V8): the estimate of the request is never below a reference count of the body its wire sends, a third of the UTF-16 units of every
    /// string the body carries for the model (system prompt, tool definitions, every message's text, calls, results and reasoning), by more
    /// than the margin the request was compiled with.
    /// </summary>
    public static IEnumerable<string> Counted(ProviderProfile profile, CompiledContext compiled)
    {
        long reference = ReferenceTokens(profile, compiled.Request);
        long estimate = compiled.Compiled.Stats.EstimatedTokens;
        if (estimate < reference - compiled.Memory.Margin)
        {
            yield return Say($"I23: the request is estimated at {estimate} tokens and its {profile.Protocol} body counts {reference}; the margin is {compiled.Memory.Margin}");
        }
    }

    /// <summary>The reference count of what the wire of <paramref name="profile"/> sends for <paramref name="request"/>.</summary>
    public static long ReferenceTokens(ProviderProfile profile, ModelRequest request)
    {
        byte[] body = profile.Protocol == ProviderProtocol.Anthropic ? AnthropicRequest.Body(request, profile) : OpenAiRequest.Body(request, profile);
        using JsonDocument parsed = JsonDocument.Parse(body);
        long units = 0;
        foreach (string member in new[] { "system", "tools", "messages" })
        {
            if (parsed.RootElement.TryGetProperty(member, out JsonElement value))
            {
                units += Units(value, member);
            }
        }

        return (units + 2) / 3;
    }

    /// <summary>
    /// I24 (X4, CV-2): for every message the ledger holds below the original, the request names an artifact from which its bytes can be read:
    /// a stub or an evicted line names the result's artifact, a payload reference the call's, and a pruned or archived message stands, as the
    /// line of its position, in the archive a marker names or in one an archive it names names. Reasoning a rebase took (R3) and messages a
    /// summary stands for (R7, whose trajectory the compaction tests cover) are left out.
    /// </summary>
    public static IEnumerable<string> Recoverable(Simulation simulation, CompiledContext compiled)
    {
        CompileResult result = compiled.Result!;
        var shown = new Dictionary<long, ModelMessage>();
        for (int at = 0; at < result.Projection.Count; at++)
        {
            if (!result.Markers.Any(marker => ReferenceEquals(marker.Form.Message, result.Projection[at])))
            {
                shown[result.Positions[at]] = result.Projection[at];
            }
        }

        HashSet<long> archived = ArchivedPositions(simulation, result);
        foreach ((long seq, Rung rung) in simulation.Record.Ledger)
        {
            string? problem = rung switch
            {
                Rung.ResultStub or Rung.PayloadStub or Rung.MetadataEvicted => shown.TryGetValue(seq, out ModelMessage? form) && NamesStored(simulation, form) ? null : "names no artifact that is stored",
                Rung.RoundPruned or Rung.SegmentArchived => archived.Contains(seq) ? null : "stands in no archive the request names",
                _ => null,
            };
            if (problem is not null)
            {
                yield return Say($"I24: message {seq} at {rung} {problem}");
            }
        }
    }

    /// <summary>
    /// I25 (provider setup of 2026-12-03): on a profile whose provider requires earlier reasoning back, every answer the request shows that was
    /// written with reasoning still carries it, and the body sends it as <c>reasoning_content</c>.
    /// </summary>
    public static IEnumerable<string> ReasoningKept(Simulation simulation, CompiledContext compiled)
    {
        if (!WireCounter.RequiresReasoning(simulation.Options.Provider))
        {
            yield break;
        }

        CompileResult result = compiled.Result!;
        int expected = 0;
        for (int at = 0; at < result.Projection.Count; at++)
        {
            if (result.Projection[at] is not AssistantMessage shown || simulation.Answers.FirstOrDefault(answer => answer.Seq == result.Positions[at]) is not { Bytes: { } bytes })
            {
                continue;
            }

            var written = (AssistantMessage)ModelCodec.DecodeMessage(Convert.FromBase64String(bytes));
            if (!written.Blocks.Any(static block => block is ThinkingBlock { Text.Length: > 0 }))
            {
                continue;
            }

            if (!shown.Blocks.Any(static block => block is ThinkingBlock { Text.Length: > 0 }))
            {
                yield return Say($"I25: the answer at message {result.Positions[at]} was written with reasoning and is shown without it");
            }

            expected += shown.Blocks.Any(static block => block is TextBlock { Text.Length: > 0 } or ToolCallBlock) ? 1 : 0;
        }

        using JsonDocument body = JsonDocument.Parse(OpenAiRequest.Body(compiled.Request, simulation.Options.Provider));
        int sent = body.RootElement.GetProperty("messages").EnumerateArray().Count(static message => message.TryGetProperty("reasoning_content", out _));
        if (sent < expected)
        {
            yield return Say($"I25: {expected} answers shown with reasoning and the body sends reasoning_content for {sent}");
        }
    }

    /// <summary>
    /// I26 (V16): a catalog marker that stood in the request before, under the same key, stands in this one with the same bytes, unless a
    /// message it covered was archived or summarised since.
    /// </summary>
    public static IEnumerable<string> MarkersStand(Simulation simulation, CompiledContext? before, CompiledContext compiled)
    {
        if (before?.Compiled.Compile?.Key is not { } key || compiled.Compiled.Compile?.Key != key)
        {
            yield break;
        }

        IReadOnlyList<MarkerRecord> now = compiled.Compiled.Parts!.Markers;
        foreach (MarkerRecord marker in before.Compiled.Parts!.Markers.Where(static marker => marker.Kind == MarkerKind.Catalog))
        {
            if (now.Contains(marker) || Markers.Range(marker.State) is not { } range)
            {
                continue;
            }

            bool gone = Enumerable.Range((int)range.First, (int)(range.Last - range.First + 1)).Any(seq => simulation.Record.Ledger.GetValueOrDefault(seq) >= Rung.SegmentArchived);
            if (!gone)
            {
                yield return Say($"I26: the catalog marker before message {marker.BeforeSeq} changed or left while its rounds stood pruned");
            }
        }
    }

    /// <summary>The positions that stand as lines of the archives the request's markers name, followed through the archives they name.</summary>
    private static HashSet<long> ArchivedPositions(Simulation simulation, CompileResult result)
    {
        var positions = new HashSet<long>();
        var queue = new Queue<string>(result.Markers.Select(static marker => marker.Form.Message!).OfType<UserMessage>().SelectMany(static marker => Ids(marker.Text)));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            string id = queue.Dequeue();
            if (!seen.Add(id) || !ArtifactId.TryParse(id, out ArtifactId parsed) || simulation.Record.Shelf.Artifact(parsed) is not { } artifact || !Archive.Is(artifact))
            {
                continue;
            }

            string content = Encoding.UTF8.GetString(simulation.Blobs.Read(artifact.Sha256));
            foreach (string line in content.Split('\n'))
            {
                if (line.StartsWith("{\"seq\":", StringComparison.Ordinal))
                {
                    positions.Add(long.Parse(line.AsSpan(7, line.IndexOf(',', StringComparison.Ordinal) - 7), CultureInfo.InvariantCulture));
                }
            }

            foreach (string named in Ids(content))
            {
                queue.Enqueue(named);
            }
        }

        return positions;
    }

    /// <summary>Whether <paramref name="form"/> names an artifact of the session whose bytes the blob store holds.</summary>
    private static bool NamesStored(Simulation simulation, ModelMessage form)
    {
        // The artifact a stub or an evicted line names is on its first "artifact:" line (a preview may quote look-alikes); a reference names
        // its payload in its arguments.
        string[] named = form switch
        {
            ToolResultMessage result when StubArtifact().Match(result.Content) is { Success: true } line => [line.Groups["id"].Value],
            AssistantMessage answer => [.. answer.Blocks.OfType<ToolCallBlock>().Select(static call => call.ArgumentsText).Where(static text => text.Contains("\"payloadArtifact\"", StringComparison.Ordinal))
                .Select(static text => JsonDocument.Parse(text).RootElement.GetProperty("payloadArtifact").GetString()!)],
            _ => [],
        };
        return named.Length > 0 && named.All(id => ArtifactId.TryParse(id, out ArtifactId parsed) && simulation.Record.Shelf.Artifact(parsed) is { } artifact && simulation.Blobs.Holds(artifact.Sha256));
    }

    [GeneratedRegex("\nartifact: (?<id>art_[0-9a-f]{32})\n", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1_000)]
    private static partial Regex StubArtifact();

    private static IEnumerable<string> Ids(string text) => ArtifactIds().Matches(text).Select(static match => match.Value).Distinct(StringComparer.Ordinal);

    /// <summary>The UTF-16 units of every string under <paramref name="element"/> but the wire's own names, and of every call's input as written.</summary>
    private static long Units(JsonElement element, string name) => element.ValueKind switch
    {
        JsonValueKind.String when name is not ("role" or "type" or "signature" or "clear_at") => element.GetString()!.Length,
        JsonValueKind.Object when name is "input" => element.GetRawText().Length,
        JsonValueKind.Object when name is "cache_control" => 0,
        JsonValueKind.Object => element.EnumerateObject().Sum(static property => Units(property.Value, property.Name)),
        JsonValueKind.Array => element.EnumerateArray().Sum(item => Units(item, name)),
        _ => 0,
    };

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex("art_[0-9a-f]{32}", RegexOptions.CultureInvariant, 1_000)]
    private static partial Regex ArtifactIds();
}
