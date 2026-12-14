using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: what leaves for the model fits the model. CV-4 lets a compile end over
/// its target only to be followed by R7 or a Capacity stop; a request whose own estimate is above the model's window is
/// never sent. And the estimate a budget is decided by counts what the provider is sent, not what it is not.
/// </summary>
public sealed class RequestBoundAuditTests
{
    private const int Window = 16_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CV4_a_request_estimated_above_the_model_window_is_never_sent()
    {
        // One read of an ordinary source file: 50,000 bytes is below read's own budget of 56 KiB, so it stands whole.
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"big.txt"}""")), ModelScript.Say("Done."));
        bench.Options = bench.Options with { Context = new CompilerOptions(WindowTokens: Window) };

        // The seven tools of P3, a head of about 4,100 tokens: with all of today's tools the head alone is above half the target
        // of this window, and such a profile is refused before anything is sent (audit 2026-12-02, V4).
        bench.Catalog = SurfaceCatalog.OfP3();
        bench.Tools.Files["big.txt"] = Branches.Text(50_000);
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read big.txt.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnModelRequested[] sent = [.. events.OfType<TurnModelRequested>()];
        ContextCompiled[] left = [.. events.OfType<ContextCompiled>().Where(compiled => sent.Any(requested => requested.TurnId == compiled.TurnId && requested.Request == compiled.Request))];
        Assert.NotEmpty(left);
        Assert.All(left, static compiled => Assert.True(compiled.Stats.EstimatedTokens <= Window, $"request {compiled.Request} left with an estimate of {compiled.Stats.EstimatedTokens} tokens for a window of {Window}"));
    }

    [Fact]
    public async Task The_estimate_of_an_answer_counts_only_what_an_OpenAI_compatible_provider_is_sent()
    {
        // The local model reasons at length; its reasoning is never sent back (OpenAiRequest.WriteAnswer), so it costs nothing.
        string reasoning = Branches.Text(30_000, 'r');
        IReadOnlyList<ModelEvent> thought = [new ThinkingDelta(reasoning), new TextDelta("ok"), new Usage(Input: 100, Output: 10_000), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(thought, ModelScript.Say("Done."));
        Assert.Equal(ProviderProtocol.OpenAiCompat, bench.Options.Provider.Protocol);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("First.", Ct);
        await session.PromptAsync("Second.", Ct);

        ContextCompiled[] compiled = [.. (await bench.EventsAsync(session.SessionId)).OfType<ContextCompiled>()];
        long grew = compiled[1].Stats.EstimatedTokens - compiled[0].Stats.EstimatedTokens;
        Assert.True(grew < 1_000, $"the second request is estimated {grew} tokens above the first, although the provider is sent only \"ok\" and \"Second.\" more");
    }
}
