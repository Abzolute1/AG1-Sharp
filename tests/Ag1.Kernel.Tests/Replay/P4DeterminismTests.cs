using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>
/// The <c>p4-*</c> transcripts (design spec P4.5; plan revision 56, D2): at least 30, each written from its
/// scenario. The scenario, run with its reactive script, gives exactly the committed responses to requests with exactly
/// the committed digests; two replays of the committed transcript, with no script at all, write the same journal event
/// for event; and every run ends as the scenario states.
/// </summary>
public sealed class P4DeterminismTests
{
    private const string WriteFixturesVariable = "AG1S_WRITE_FIXTURES";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names => [.. P4ReplayScenarios.All.Select(static scenario => scenario.Name)];

    private static string FixturePath(string name) => RepositoryPaths.Fixture("transcripts", $"p4-{name}.jsonl");

    [Fact]
    public void There_are_at_least_thirty_scenarios_and_each_has_its_fixture()
    {
        Assert.True(P4ReplayScenarios.All.Count >= 30, P4ReplayScenarios.All.Count + " scenarios");
        Assert.Equal(P4ReplayScenarios.All.Count, P4ReplayScenarios.All.Select(static scenario => scenario.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(P4ReplayScenarios.All, static scenario => Assert.True(File.Exists(FixturePath(scenario.Name)), $"fixtures/transcripts/p4-{scenario.Name}.jsonl is missing"));
    }

    /// <summary>
    /// The fixture is never written by hand: run once with <c>AG1S_WRITE_FIXTURES=1</c>, this test writes it from a
    /// run of the scenario's script. Otherwise the script, run again, must answer exactly as the fixture says, to
    /// requests with exactly its digests.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_fixture_is_what_the_scenario_answers_to_requests_with_their_digests(string name)
    {
        P4ReplayScenario scenario = P4ReplayScenarios.Named(name);
        var model = new ReactiveModel([.. scenario.Steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;

        IReadOnlyList<EventPayload> events = await RunAsync(scenario, bench);

        string answered = scenario.Answer(model.Requests).Format();
        if (string.Equals(Environment.GetEnvironmentVariable(WriteFixturesVariable), "1", StringComparison.Ordinal))
        {
            string target = FixturePath(name);
            string temporary = target + "." + Path.GetRandomFileName();
            try
            {
                await File.WriteAllTextAsync(temporary, answered, Ct);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        Assert.Equal(await File.ReadAllTextAsync(FixturePath(name), Ct), answered);
        scenario.End(events);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Two_replays_of_the_fixture_write_the_same_journal_and_end_as_the_scenario_states(string name)
    {
        P4ReplayScenario scenario = P4ReplayScenarios.Named(name);

        (IReadOnlyList<(string Type, Sha256Digest Payload)> first, IReadOnlyList<EventPayload> events) = await ReplayAsync(scenario, FakeModelProvider.FromFile(FixturePath(name)));
        (IReadOnlyList<(string Type, Sha256Digest Payload)> second, _) = await ReplayAsync(scenario, FakeModelProvider.FromFile(FixturePath(name)));

        Assert.Equal(first, second);
        scenario.End(events);
    }

    private static async Task<(IReadOnlyList<(string Type, Sha256Digest Payload)> Journal, IReadOnlyList<EventPayload> Events)> ReplayAsync(P4ReplayScenario scenario, FakeModelProvider model)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(model);
        IReadOnlyList<EventPayload> events = await RunAsync(scenario, bench);
        Assert.Equal(model.Transcript.Entries.Count, model.Requests.Count);
        return (await bench.FingerprintAsync(), events);
    }

    private static async Task<IReadOnlyList<EventPayload>> RunAsync(P4ReplayScenario scenario, KernelBench bench)
    {
        await scenario.Setup(bench);
        SessionActor session = await bench.StartSessionAsync();
        await scenario.Run(bench, session, Ct);
        return await bench.EventsAsync(session.SessionId);
    }
}
