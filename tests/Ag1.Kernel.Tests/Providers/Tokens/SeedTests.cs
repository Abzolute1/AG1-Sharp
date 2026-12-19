using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Models;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Kernel.Tests.Providers.Tokens;

/// <summary>
/// AC-5.15's seed (P5.4 contract 10, AS-21; plan revision 65, design notes C4): a local
/// server that answers <c>/tokenize</c> seeds the session once, before its first compile, from the exact count of the
/// user's first message; one that answers 404 leaves the heuristic, and no error surfaces; a session that does not
/// calibrate, or talks to a remote profile, never asks.
/// </summary>
public sealed class SeedTests
{
    // 30 UTF-16 units: an estimate of 10 tokens.
    private const string Prompt = "Count these words for me, now.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_server_that_answers_tokenize_seeds_the_first_compile_with_the_exact_count()
    {
        var egress = Answering("""{"tokens":[1,2,3,4,5,6,7,8,9,10,11,12,13]}""", 200);
        await using KernelBench bench = await BenchAsync(egress);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync(Prompt, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnId turn = events.OfType<TurnStarted>().Single().TurnId;
        ContextCalibrationSeeded seeded = Assert.Single(events.OfType<ContextCalibrationSeeded>());
        Assert.Equal(new ContextCalibrationSeeded(turn, 13, 10), seeded);
        Assert.True(events.ToList().IndexOf(seeded) < events.ToList().IndexOf(events.OfType<ContextCompiled>().First()));
        Assert.Empty(events.OfType<ContextCalibrated>());
        Assert.Empty(events.OfType<ContextRebased>());
        EgressRequest asked = Assert.Single(egress.Sent);
        Assert.Equal(Prompt, System.Text.Json.JsonDocument.Parse(asked.Body!.Value).RootElement.GetProperty("content").GetString());

        // The first compile is under 1.3: its estimate is what the same session unseeded estimates, times 1.3, within rounding.
        await using KernelBench unseeded = await BenchAsync(Answering("{}", 404));
        SessionActor plain = await unseeded.StartSessionAsync();
        await plain.PromptAsync(Prompt, Ct);
        long seededFixed = events.OfType<ContextCompiled>().First().Compile!.FixedTokens;
        long plainFixed = (await unseeded.EventsAsync(plain.SessionId)).OfType<ContextCompiled>().First().Compile!.FixedTokens;
        Assert.InRange((decimal)seededFixed / plainFixed, 1.29m, 1.31m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_photo_seeds_only_from_words_the_model_sees(bool withWords)
    {
        var counter = new CountingCounter(13);
        await using KernelBench bench = await BenchAsync(counter);
        SessionActor session = await bench.StartSessionAsync();
        var image = new ImagePart("a-private-name.jpg", "image/jpeg", Sha256Digest.Compute([1]), 512, 512);
        string line = AttachedImageBlocks.Line(image, Sha256Digest.Compute([2]));
        string first = withWords ? Prompt + "\n" + line : line;

        TurnResult sent = await session.PromptAsync(first, Ct);
        Assert.Equal(TurnOutcome.EndTurn, sent.Outcome);
        await session.PromptAsync("Add 12 and 40", Ct);

        var seeds = (await bench.EventsAsync(session.SessionId)).OfType<ContextCalibrationSeeded>();
        if (withWords)
        {
            Assert.Equal([Prompt], counter.Asked);
            Assert.Equal(new ContextCalibrationSeeded(sent.TurnId, 13, 10), Assert.Single(seeds));
        }
        else
        {
            Assert.Empty(counter.Asked);
            Assert.Empty(seeds);
        }
    }

    [Fact]
    public async Task A_server_that_answers_404_leaves_the_heuristic_and_no_error_surfaces()
    {
        var egress = Answering("""{"error":"not found"}""", 404);
        await using KernelBench bench = await BenchAsync(egress);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync(Prompt, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Empty(events.OfType<ContextCalibrationSeeded>());
        Assert.Empty(events.OfType<ContextCalibrated>());
        Assert.Single(egress.Sent);
    }

    [Fact]
    public async Task A_session_is_seeded_once_and_not_again_when_it_is_resumed()
    {
        var counter = new CountingCounter(13);
        await using KernelBench bench = await BenchAsync(counter);
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await session.PromptAsync(Prompt, Ct);
        await session.PromptAsync("A second message.", Ct);

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("A third message.", Ct);

        Assert.Equal([Prompt], counter.Asked);
        Assert.Single((await bench.EventsAsync(id)).OfType<ContextCalibrationSeeded>());
    }

    [Fact]
    public async Task A_session_that_does_not_calibrate_or_talks_to_a_remote_profile_is_never_seeded()
    {
        var counter = new CountingCounter(13);
        await using KernelBench off = await BenchAsync(counter);
        off.Options = off.Options with { CalibrateTokens = false };
        await (await off.StartSessionAsync()).PromptAsync(Prompt, Ct);

        await using KernelBench remote = await BenchAsync(counter);
        remote.Options = remote.Options with { Provider = ProviderProfile.AnthropicDefault };
        await (await remote.StartSessionAsync()).PromptAsync(Prompt, Ct);

        await using KernelBench none = await KernelBench.CreateAsync(ModelScript.Say("Done."));
        none.Options = none.Options with { CalibrateTokens = true };
        SessionActor uncounted = await none.StartSessionAsync();
        await uncounted.PromptAsync(Prompt, Ct);

        Assert.Empty(counter.Asked);
        Assert.Empty((await none.EventsAsync(uncounted.SessionId)).OfType<ContextCalibrationSeeded>());
    }

    [Fact]
    public async Task A_count_of_zero_seeds_nothing()
    {
        var zero = new CountingCounter(0);
        await using KernelBench bench = await BenchAsync(zero);
        SessionActor session = await bench.StartSessionAsync();
        TurnResult result = await session.PromptAsync(Prompt, Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Equal([Prompt], zero.Asked);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<ContextCalibrationSeeded>());
    }

    private static async Task<KernelBench> BenchAsync(ScriptedEgress egress) => await BenchAsync(new LocalTokenizer(egress, new FakeTimeProvider()));

    private static async Task<KernelBench> BenchAsync(ITokenCounter counter)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Done."), ModelScript.Say("Done."), ModelScript.Say("Done."));
        bench.Tokens = counter;
        bench.Options = bench.Options with { CalibrateTokens = true, Provider = ProviderProfile.LocalDefault };
        return bench;
    }

    private static ScriptedEgress Answering(string body, int status) => ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: status, contentType: "application/json");

    /// <summary>A counter that gives one count and keeps every text it was asked about.</summary>
    private sealed class CountingCounter(int count) : ITokenCounter
    {
        private readonly List<string> _asked = [];

        public IReadOnlyList<string> Asked => _asked;

        public Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken)
        {
            _asked.Add(text);
            return Task.FromResult<int?>(count);
        }
    }
}
