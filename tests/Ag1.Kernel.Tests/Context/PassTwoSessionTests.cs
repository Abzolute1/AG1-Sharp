using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compaction;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Context.CompactionTests;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Context virtualization pass 2A in sessions (audit 2026-12-02): the digest of the body that left and the estimate of the request on the
/// response (V15, V13), the exact count near the edge (V13), what a summary stands for kept and named (X4), and what was archived given to
/// the summary request (X4, V14).
/// </summary>
public sealed class PassTwoSessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_answer_is_journaled_with_the_digest_of_the_body_that_left_and_the_estimate_of_its_request()
    {
        const string Body = "sha256:2c26b46b68ffc68ff99b453c1d30413413422d706483bfa0f98a5e886266e7ae";
        IReadOnlyList<ModelEvent> answered = [new RequestSent(Body, 42), .. ModelScript.Say("Done.")];
        await using KernelBench bench = await KernelBench.CreateAsync(answered);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Hello.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnModelResponded responded = Assert.Single(events.OfType<TurnModelResponded>());
        Assert.Equal(Sha256Digest.Parse(Body), responded.RequestBody);
        Assert.Equal(Assert.Single(events.OfType<ContextCompiled>()).Stats.EstimatedTokens, responded.EstimatedTokens);
    }

    [Fact]
    public async Task Counting_near_the_edge_keeps_the_image_allowance_when_only_text_is_tokenized()
    {
        var simulation = new Simulation(Simulation.OptionsFor(60_000, 4_096, ProviderProtocol.OpenAiCompat));
        simulation.Prompt("Edit this photo.");
        CompiledContext compiled = simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []));
        int estimate = (int)compiled.Compiled.Stats.EstimatedTokens;
        var memory = new WorkingMemory(estimate + 4_096 + 900, 4_096, 1, 1, 900);
        var counter = new CountingCounter(estimate);
        var profile = ProviderProfile.LocalDefault;
        var image = new ImagePart("test.jpg", "image/jpeg", Sha256Digest.Compute([1]), 512, 512);
        var request = compiled.Request with { Messages = [new UserMessage("Edit this photo.", [image])] };
        var near = compiled with { Memory = memory, Request = request };
        CompiledContext ordinary = await ExactCount.WithAsync(near, counter, profile, Ct);
        long text = estimate + 2L * ExactCount.TemplateTokensPerMessage;
        Assert.Equal(text + ImageCost.Tokens(ImageWire.Local, image), ordinary.Compiled.Stats.ExactTokens);

        // An explicit edit has only one live reference. Earlier pictures no longer count a second time.
        CompiledContext live = await ExactCount.WithAsync(near with { ImageAllowance = 720 }, counter, profile, Ct);
        Assert.Equal(text + 720, live.Compiled.Stats.ExactTokens);
        Assert.All(counter.Asked, words => Assert.DoesNotContain("test.jpg", words, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Near_the_edge_and_only_there_the_session_s_own_server_counts_the_request_and_its_count_decides()
    {
        var simulation = new Simulation(Simulation.OptionsFor(60_000, 4_096, ProviderProtocol.OpenAiCompat));
        simulation.Prompt("Count me.");
        CompiledContext compiled = simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []));
        int estimate = (int)compiled.Compiled.Stats.EstimatedTokens;
        CompiledContext near = compiled with { Memory = new WorkingMemory(estimate + 4_096 + 900, 4_096, 1, 1, 900) };
        CompiledContext far = compiled with { Memory = new WorkingMemory(estimate * 4, 4_096, 1, 1, 900) };
        var counter = new CountingCounter(estimate + 5_000);

        Assert.Same(far, await ExactCount.WithAsync(far, counter, ProviderProfile.LocalDefault, Ct));
        Assert.Same(near, await ExactCount.WithAsync(near, counter, ProviderProfile.AnthropicDefault, Ct));
        Assert.Empty(counter.Asked);

        CompiledContext counted = await ExactCount.WithAsync(near, counter, ProviderProfile.LocalDefault, Ct);
        string asked = Assert.Single(counter.Asked);
        Assert.Contains(SystemPrompt.Text, asked, StringComparison.Ordinal);
        Assert.Contains("Count me.", asked, StringComparison.Ordinal);
        Assert.Equal(estimate + 5_000 + (ExactCount.TemplateTokensPerMessage * (compiled.Request.Messages.Count + 1)), counted.Compiled.Stats.ExactTokens);

        // The estimate alone fits; the server's count, far above it, does not: what the server counted decides.
        Assert.True(RequestGate.Fits(near));
        Assert.False(RequestGate.Fits(counted));
    }

    [Fact]
    public async Task A_summary_names_the_archive_of_what_it_stands_for_and_the_archive_holds_those_messages_as_they_were_sent()
    {
        var model = new CompactingModel((_, _) => Summary("Read the four files."), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        CompactionActivated activated = events.OfType<CompactionActivated>().Last();
        ArtifactRecorded trajectory = events.OfType<ArtifactRecorded>().Single(artifact => artifact.ArtifactId == activated.TrajectoryRef);
        Assert.True(Archive.Is(trajectory));
        Assert.Equal(Archive.Trajectory, trajectory.Selector);
        string content = Encoding.UTF8.GetString(await ArtifactContent.ReadAsync(bench.Writer.Blobs, trajectory, Ct));
        Assert.StartsWith(Archive.Header + "\n", content, StringComparison.Ordinal);

        // Every message up to the cut stands there as the summary request that stood for it was given it: as it was last shown.
        ModelRequest asked = model.Summaries[^1];
        Assert.Contains("{\"seq\":1,\"message\":" + Encoding.UTF8.GetString(ModelCodec.EncodeMessage(asked.Messages.OfType<UserMessage>().First(static message => !message.Text.StartsWith("<untrusted", StringComparison.Ordinal)))) + "}", content, StringComparison.Ordinal);
        string[] lines = [.. content.Split('\n').Skip(1).Where(static line => line.Length > 0).Select(static line => JsonDocument.Parse(line).RootElement.GetProperty("message").GetRawText())];
        ModelMessage[] held = [.. lines.Select(static line => ModelCodec.DecodeMessage(Encoding.UTF8.GetBytes(line)))];
        Assert.Contains(held, static message => message is ToolResultMessage);
        Assert.All(held, message => Assert.Contains(asked.Messages, sent => ModelCodec.EncodeMessage(sent).AsSpan().SequenceEqual(ModelCodec.EncodeMessage(message))));

        // The summary marker names it, and the model can read it with the artifact tool.
        Assert.Contains(model.Requests[^1].Messages.OfType<UserMessage>(), message => message.Text.Contains("in artifact " + trajectory.ArtifactId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_a_marker_archived_is_given_to_a_summary_after_the_marker_that_names_it()
    {
        // A small window and many small rounds: rounds are pruned behind a marker that names their archive.
        var dice = new SessionDice(5);
        var simulation = new Simulation(Simulation.OptionsFor(36_000, 1_024, ProviderProtocol.OpenAiCompat));
        simulation.Prompt("Read them all.");
        CompiledContext? compiled = null;
        // Compact R4 markers can keep all sixty original rounds visible. Keep filling the
        // same window until an archive actually exists before checking its summary input.
        for (int round = 0; round < 120 && compiled?.Result?.Markers.Any(static marker => marker.Kind == MarkerKind.Catalog && marker.Archive is not null) != true; round++)
        {
            compiled = simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []));
            simulation.Send(compiled);
            using JsonDocument read = JsonDocument.Parse("""{"path":"f.txt"}""");
            ToolCallBlock call = new("c" + round.ToString(System.Globalization.CultureInfo.InvariantCulture), "read", read.RootElement.Clone());
            simulation.Answer(new AssistantMessage([call]), [call], _ => (dice.Text(2_500), false));
        }

        Marker marker = compiled!.Result!.Markers.First(static marker => marker.Kind == MarkerKind.Catalog && marker.Archive is not null);
        IReadOnlyList<ModelMessage> input = (await SummaryInput.ReadAsync(compiled, simulation.Record.Messages[^1].MessageSeq, simulation.Record, simulation.Blobs, FormRenderer.Default, simulation.Assembler.Compaction.Boundary, Ct))!;

        int at = input.ToList().FindIndex(message => ReferenceEquals(message, marker.Form.Message));
        Assert.True(at >= 0, "the summary input lacks the marker");
        string archived = Assert.IsType<UserMessage>(input[at + 1]).Text;
        Assert.Contains($"[What artifact {marker.Archive!.ArtifactId} holds:", archived, StringComparison.Ordinal);
        Assert.Contains(Encoding.UTF8.GetString(marker.Archive.Content).Split('\n')[1], archived, StringComparison.Ordinal);
    }

    /// <summary>A server's count that notes every text it was asked for.</summary>
    private sealed class CountingCounter(int count) : ITokenCounter
    {
        public List<string> Asked { get; } = [];

        public Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken)
        {
            Asked.Add(text);
            return Task.FromResult<int?>(count);
        }
    }
}
