using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Secrets;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Replay;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Providers.Recorder;

/// <summary>
/// The recorder through a Kernel session (P5.4 contract 11; plan revision 66, design notes
/// C1 and C5): each P3 replay scenario, recorded as it runs, gives the digests a canonical run committed with its fixture
/// and the fixture's answers with their deltas joined; a second session replays the recording strictly, request by
/// request, and ends its turns as the first did.
/// </summary>
public sealed class ReplayTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names => [.. ReplayScenarios.All.Select(static scenario => scenario.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task A_recorded_session_carries_the_canonical_digests_and_replays_strictly(string name)
    {
        ReplayScenario scenario = ReplayScenarios.Named(name);
        Transcript committed = Transcript.Parse(await File.ReadAllTextAsync(RepositoryPaths.Fixture("transcripts", $"p3-{name}.jsonl"), Ct));
        var file = new StringBuilder();

        IReadOnlyList<TurnOutcome> first = await RunAsync(scenario, new FakeModelProvider(Transcript.Parse(scenario.Transcript), strict: false), file);
        Transcript recorded = Transcript.Parse(file.ToString());
        var replay = new FakeModelProvider(recorded, strict: true);
        IReadOnlyList<TurnOutcome> second = await RunAsync(scenario, replay, file: null);

        Assert.Equal(0, recorded.Seed);
        Assert.Equal(committed.Entries.Select(static entry => entry.ExpectRequestDigest), recorded.Entries.Select(static entry => entry.ExpectRequestDigest));
        Assert.Equal(committed.Entries.Select(static entry => TranscriptRedaction.Apply(entry.Respond, new Redactor()).Events), recorded.Entries.Select(static entry => entry.Respond));
        Assert.Equal(recorded.Entries.Count, replay.Requests.Count);
        Assert.Equal(first, second);
    }

    private static async Task<IReadOnlyList<TurnOutcome>> RunAsync(ReplayScenario scenario, FakeModelProvider model, StringBuilder? file)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(model);
        if (file is not null)
        {
            bench.ModelOverride = new RecordingModelProvider(model, _ => new Appending(file), new Redactor());
        }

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

        return [.. (await bench.EventsAsync(session.SessionId)).OfType<TurnEnded>().Select(static ended => ended.Outcome)];
    }

    /// <summary>A file in memory: what is written to a stream is added to the text when the stream is disposed.</summary>
    private sealed class Appending(StringBuilder text) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                text.Append(Encoding.UTF8.GetString(ToArray()));
            }

            base.Dispose(disposing);
        }
    }
}
