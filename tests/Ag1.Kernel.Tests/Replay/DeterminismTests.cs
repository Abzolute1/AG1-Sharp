using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>
/// Design spec AC-3.02, AC-3.19: every transcript, replayed twice with the test's clock and identifier
/// sequence, writes the same journal, event for event; both runs are strict, the first against the request digests
/// committed with the fixture (revision 19, S-P3-44) and the second against the first's; and in every transcript the
/// head and history of each request begin the next.
/// </summary>
public sealed class DeterminismTests
{
    private const string WriteFixturesVariable = "AG1S_WRITE_FIXTURES";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names => [.. ReplayScenarios.All.Select(static scenario => scenario.Name)];

    private static string FixturePath(string name) => RepositoryPaths.Fixture("transcripts", $"p3-{name}.jsonl");

    [Fact]
    public void There_are_at_least_twelve_scenarios_and_each_has_its_fixture()
    {
        Assert.True(ReplayScenarios.All.Count >= 12);
        Assert.Equal(ReplayScenarios.All.Count, ReplayScenarios.All.Select(static scenario => scenario.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(ReplayScenarios.All, static scenario => Assert.True(File.Exists(FixturePath(scenario.Name)), $"fixtures/transcripts/p3-{scenario.Name}.jsonl is missing"));
    }

    /// <summary>
    /// The fixture files are written from the scenarios, never by hand: their responses are the scenario's, and
    /// their request digests those of a canonical run (revision 19, S-P3-44). After changing a scenario, or the
    /// system prompt or the tool surface on purpose, run these tests once with <c>AG1S_WRITE_FIXTURES=1</c>: the
    /// replay test then writes each file from a run that checks no digest, and the change is committed with its reason.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_fixture_is_the_scenario_as_written_down_with_a_digest_for_every_request(string name)
    {
        Transcript committed = Transcript.Parse(await File.ReadAllTextAsync(FixturePath(name), Ct));
        var responses = new Transcript(committed.Seed, [.. committed.Entries.Select(static entry => entry with { ExpectRequestDigest = null })]);

        Assert.Equal(ReplayScenarios.Named(name).Transcript, responses.Format());
        Assert.All(committed.Entries, static entry => Assert.NotNull(entry.ExpectRequestDigest));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Two_replays_write_the_same_journal_and_make_the_same_requests(string name)
    {
        ReplayScenario scenario = ReplayScenarios.Named(name);

        // The first run is strict against the digests committed with the fixture (revision 19, S-P3-44), so a build
        // that makes any request differently fails here; in write mode it checks none and writes them.
        bool write = string.Equals(Environment.GetEnvironmentVariable(WriteFixturesVariable), "1", StringComparison.Ordinal);
        FakeModelProvider canonical = write ? new FakeModelProvider(Transcript.Parse(scenario.Transcript), strict: false) : FakeModelProvider.FromFile(FixturePath(name));
        (IReadOnlyList<(string Type, Sha256Digest Payload)> first, Transcript recorded, IReadOnlyList<ModelRequest> requests, _) =
            await ReplayAsync(scenario, canonical);
        if (write)
        {
            string target = FixturePath(name);
            string temporary = target + "." + Path.GetRandomFileName();
            try
            {
                await File.WriteAllTextAsync(temporary, recorded.Format(), Ct);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        (IReadOnlyList<(string Type, Sha256Digest Payload)> second, _, _, IReadOnlyList<EventPayload> events) =
            await ReplayAsync(scenario, new FakeModelProvider(recorded, strict: true));

        Assert.Equal(first, second);
        Assert.Equal(scenario.Responses.Count, requests.Count);
        Assert.Empty(RequestPrefix.Problems(requests));
        Assert.All(recorded.Entries, static entry => Assert.NotNull(entry.ExpectRequestDigest));
        Assert.Equal(scenario.Prompts.Count, events.OfType<TurnEnded>().Count());
        Assert.DoesNotContain(events.OfType<TurnEnded>(), static ended => ended.Outcome == TurnOutcome.Failed);
        for (int at = 0; at < events.Count; at++)
        {
            if (events[at] is TurnModelRequested)
            {
                Assert.IsType<ContextCompiled>(events[at - 1]);
            }
        }
    }


    private static async Task<(IReadOnlyList<(string Type, Sha256Digest Payload)> Journal, Transcript Recorded, IReadOnlyList<ModelRequest> Requests, IReadOnlyList<EventPayload> Events)> ReplayAsync(
        ReplayScenario scenario, FakeModelProvider model)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(model);
        foreach ((string path, string content) in scenario.Files)
        {
            bench.Tools.Files[path] = content;
        }

        foreach (bool approve in scenario.Approvals)
        {
            _ = approve ? bench.Presenter.Approve() : bench.Presenter.Deny();
        }

        await bench.SetModeAsync(scenario.Mode);
        SessionActor session = await bench.StartSessionAsync();
        foreach (string prompt in scenario.Prompts)
        {
            await session.PromptAsync(prompt, Ct);
        }

        return (await bench.FingerprintAsync(), model.Recorded(), model.Requests, await bench.EventsAsync(session.SessionId));
    }
}
