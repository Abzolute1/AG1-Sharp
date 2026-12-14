using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>
/// A parallel run replays (parallel subagents of 2026-12-03): three children run at once, each reading and answering, and the run's
/// transcript, <c>fixtures/transcripts/parallel-survey.jsonl</c>, is what the script answered to requests with exactly their digests;
/// two replays of it, with no script at all, write the same journal event for event, so the interleaving of the children's work and
/// results is the same each time.
/// </summary>
public sealed class ParallelReplayTests
{
    private const string WriteFixturesVariable = "AG1S_WRITE_FIXTURES";
    private const string Prompt = "Survey the repository.";
    private static readonly string[] Scouts = ["survey alpha", "survey beta", "survey gamma"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string FixturePath => RepositoryPaths.Fixture("transcripts", "parallel-survey.jsonl");

    /// <summary>What the model answers to the last of <paramref name="requests"/>: told apart by the conversation's marker and how often it asked.</summary>
    private static IReadOnlyList<ModelEvent> Answer(IReadOnlyList<ModelRequest> requests)
    {
        static string Marker(ModelRequest request)
        {
            string asked = string.Join("\n", request.Messages.OfType<UserMessage>().Select(static message => message.Text));
            return Scouts.FirstOrDefault(scout => asked.Contains(scout, StringComparison.Ordinal)) ?? Prompt;
        }

        string marker = Marker(requests[^1]);
        int before = requests.Take(requests.Count - 1).Count(request => string.Equals(Marker(request), marker, StringComparison.Ordinal));
        return (marker, before) switch
        {
            (Prompt, 0) => ModelScript.Call([.. Scouts.Select((scout, index) => ("t" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "task", "{\"profile\":\"explore\",\"prompt\":\"" + scout + "\"}"))]),
            (Prompt, _) => ModelScript.Say("The survey is done."),
            (_, 0) => ModelScript.Call(("r-" + marker, "read", "{\"path\":\"notes.txt\"}")),
            _ => ModelScript.Say(marker + ": the notes say release on Friday."),
        };
    }

    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Steps => [.. Enumerable.Repeat<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>(Answer, 8)];

    private static async Task<IReadOnlyList<EventPayload>> RunAsync(KernelBench bench)
    {
        bench.Options = bench.Options with { Provider = ProviderProfile.AnthropicDefault, Agents = 3 };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "release: Friday\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync(Prompt, Ct);
        return await bench.EventsAsync(session.SessionId);
    }

    private static void End(IReadOnlyList<EventPayload> events)
    {
        Assert.Equal(3, events.OfType<SubagentCompleted>().Count());
        Assert.Equal(TurnOutcome.EndTurn, Assert.Single(events.OfType<TurnEnded>()).Outcome);
        Assert.Equal(3, Subagents.ParallelSubagentTests.MostRunning(events));
    }

    [Fact]
    public async Task The_fixture_is_what_the_script_answers_to_requests_with_their_digests()
    {
        var model = new ReactiveModel(Steps);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;

        IReadOnlyList<EventPayload> events = await RunAsync(bench);

        string answered = new Transcript(seed: 1, [.. model.Requests.Select((request, index) => new TranscriptEntry(ModelCodec.RequestDigest(request), Answer([.. model.Requests.Take(index + 1)])))]).Format();
        if (string.Equals(Environment.GetEnvironmentVariable(WriteFixturesVariable), "1", StringComparison.Ordinal))
        {
            await File.WriteAllTextAsync(FixturePath, answered, Ct);
        }

        Assert.Equal(await File.ReadAllTextAsync(FixturePath, Ct), answered);
        Assert.Equal(8, model.Requests.Count);
        End(events);
    }

    [Fact]
    public async Task Two_replays_of_the_fixture_write_the_same_journal_with_the_children_interleaved_the_same_way()
    {
        (IReadOnlyList<(string Type, Sha256Digest Payload)> first, IReadOnlyList<EventPayload> events) = await ReplayAsync();
        (IReadOnlyList<(string Type, Sha256Digest Payload)> second, _) = await ReplayAsync();

        Assert.Equal(first, second);
        End(events);

        // The children's work interleaves: the second child is spawned before the first has ended.
        int firstEnded = events.Select((payload, index) => (payload, index)).First(static pair => pair.payload is SubagentCompleted).index;
        int secondSpawned = events.Select((payload, index) => (payload, index)).Where(static pair => pair.payload is SubagentSpawned).Skip(1).First().index;
        Assert.True(secondSpawned < firstEnded);
    }

    private static async Task<(IReadOnlyList<(string Type, Sha256Digest Payload)> Journal, IReadOnlyList<EventPayload> Events)> ReplayAsync()
    {
        FakeModelProvider model = FakeModelProvider.FromFile(FixturePath);
        await using KernelBench bench = await KernelBench.CreateAsync(model);
        IReadOnlyList<EventPayload> events = await RunAsync(bench);
        Assert.Equal(model.Transcript.Entries.Count, model.Requests.Count);
        return (await bench.FingerprintAsync(), events);
    }
}
