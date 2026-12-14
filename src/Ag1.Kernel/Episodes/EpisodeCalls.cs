using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Episodes;

/// <summary>
/// The <c>episode</c> tool's calls (P4.4 contract 5; plan revision 38, S4). <c>open</c> and <c>close</c> become
/// <c>episode.opened</c> and <c>episode.closed</c>, whose rules the journal keeps (D5): one open episode, at most 20
/// claims under task state's rules, a range inside the episode's own events, and <c>completed</c> only with a receipt
/// that passed. <c>search</c> ranks the workspace's closed episodes and changes nothing.
/// </summary>
internal sealed class EpisodeCalls
{
    private const int DefaultLimit = 5;
    private const int ShownClaims = 3;

    private readonly ExecutionScope _scope;

    public EpisodeCalls(ExecutionScope scope) => _scope = scope;

    public async Task<KernelPlan> PlanAsync(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        switch (Text(arguments, "op"))
        {
            case "open":
                var opened = new EpisodeOpened(EpisodeId.New(_scope.Ports.Ids), Text(arguments, "title")!);
                return new KernelPlan([opened], CognitionJson.Build(writer =>
                {
                    writer.WriteStartObject("episode");
                    writer.WriteString("id", opened.EpisodeId.ToString());
                    writer.WriteString("title", opened.Title);
                    writer.WriteEndObject();
                }));
            case "close":
                return Close(arguments, verified);
            default:
                IReadOnlyList<ClosedEpisode> corpus = await _scope.Ports.Reader.ListClosedEpisodesAsync(_scope.Record.WorkspaceId, CancellationToken.None).ConfigureAwait(false);
                int limit = arguments.TryGetProperty("limit", out JsonElement given) ? given.GetInt32() : DefaultLimit;
                IReadOnlyList<(EpisodeText Text, int Score)> ranked = EpisodeRanking.Rank(EpisodeRanking.Best(Text(arguments, "query")!, corpus), verified, limit);
                return new KernelPlan([], CognitionJson.Build(writer =>
                {
                    writer.WriteStartArray("episodes");
                    foreach ((EpisodeText text, int score) in ranked)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("id", text.Episode.EpisodeId.ToString());
                        writer.WriteString("title", text.Episode.Title);
                        writer.WriteString("outcome", text.Episode.Outcome);
                        writer.WriteNumber("score", score);
                        writer.WriteStartArray("claims");
                        foreach (string claim in text.Claims.Take(ShownClaims))
                        {
                            writer.WriteStringValue(claim);
                        }

                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                }));
        }
    }

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private KernelPlan Close(JsonElement arguments, IReadOnlyDictionary<string, string?>? verified)
    {
        (EpisodeId id, string _, long openedSeq) = _scope.Record.OpenEpisode
            ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "No episode is open in this session; op open starts one.");
        KernelToolRun.RequireFiles(arguments, verified);
        EpisodeClaim[] claims = arguments.TryGetProperty("claims", out JsonElement given)
            ? [.. given.EnumerateArray().Select(static claim => new EpisodeClaim(
                CognitionJson.Parse<TaskEntryKind>(Text(claim, "kind")) ?? TaskEntryKind.None,
                Text(claim, "statement")!,
                claim.TryGetProperty("sources", out JsonElement sources) ? [.. sources.EnumerateArray().Select(static source => source.GetString()!)] : [],
                CognitionJson.Parse<Confidence>(Text(claim, "confidence"))))]
            : [];
        EpisodeOutcome outcome = CognitionJson.Parse<EpisodeOutcome>(Text(arguments, "outcome")) ?? EpisodeOutcome.None;
        if (outcome == EpisodeOutcome.Completed && !claims.Any(static claim => claim.Sources.Any(static source => source.StartsWith("verify:", StringComparison.Ordinal))))
        {
            // Said before the journal refuses it as a broken precondition, with what to do (the live campaign of 2026-12-04).
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "outcome completed needs a claim whose sources cite a passed check (verify:<vrf id>, from check); without one, close it as partial.");
        }

        // The range is the episode's own events: from its opening to the last event before this close (D5).
        var closed = new EpisodeClosed(id, outcome, claims, openedSeq, _scope.Record.LastSeq);
        return new KernelPlan([closed], CognitionJson.Build(writer =>
        {
            writer.WriteStartObject("episode");
            writer.WriteString("id", id.ToString());
            writer.WriteString("outcome", CognitionJson.Word(outcome));
            writer.WriteNumber("claims", claims.Length);
            writer.WriteNumber("firstSeq", closed.FirstSeq);
            writer.WriteNumber("lastSeq", closed.LastSeq);
            writer.WriteEndObject();
        }));
    }
}
