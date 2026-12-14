using System.Runtime.CompilerServices;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.Providers.Tokens;

/// <summary>
/// AC-5.15's rebases in a session (P5.4 contract 10; plan revision 65, design notes C1 to
/// C3): a drift of 10 % or less never rebases, a larger one rebases exactly once, a smaller one waits for the next change
/// of key, and a resumed session keeps its factor. The model counts each request's input as a stated multiple of the
/// heuristic estimate it was compiled with.
/// </summary>
public sealed class RebaseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Drifts_of_ten_percent_or_less_never_rebase()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, [1.09m, 1.09m, 1.09m, 1.09m, 1.09m, 1.09m, 1.09m, 1.09m]);

        await PromptAsync(session, 8);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<ContextCalibrated>());
        Assert.Empty(events.OfType<ContextRebased>());
        Assert.Single(events.OfType<ContextCompiled>().Select(static compiled => compiled.Compile!.Key).Distinct());
        Assert.InRange(Average(events), 1.06m, 1.0999m);
    }

    [Fact]
    public async Task A_drift_above_ten_percent_is_taken_once_under_the_average_it_reached_and_changes_no_key()
    {
        // Changed in this pass (audit 2026-12-02, V9): a drift rebased, the factor being part of the key, and a rebase under a new
        // key threw an activated compaction and every reduction away. The factor changes estimates, never a byte that was sent.
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, [1.75m, 1.15m, 1.15m, 1.15m, 1.15m, 1.15m]);

        await PromptAsync(session, 6);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ContextCalibrated calibrated = Assert.Single(events.OfType<ContextCalibrated>());
        TurnId second = events.OfType<TurnStarted>().ElementAt(1).TurnId;
        Assert.Equal((second, 1), (calibrated.TurnId, calibrated.Request));
        Assert.InRange(calibrated.FactorTenThousandths, 11_490, 11_510);
        Assert.DoesNotContain(events.OfType<ContextRebased>(), static rebased => rebased.Key is not null);

        // The factor is journaled in the batch of the compile that uses it first, under the session's one key.
        int at = events.ToList().IndexOf(calibrated);
        ContextCompiled compiled = events.Skip(at).OfType<ContextCompiled>().First();
        Assert.Equal(second, compiled.TurnId);
        Assert.Single(events.OfType<ContextCompiled>().Select(static one => one.Compile!.Key).Distinct());

        // The head and the tail, alike in every request, are estimated under the new factor from then on.
        decimal ratio = (decimal)compiled.Compile!.FixedTokens / events.OfType<ContextCompiled>().First().Compile!.FixedTokens;
        Assert.InRange(ratio, 1.14m, 1.16m);
    }

    [Fact]
    public async Task A_smaller_drift_is_taken_at_the_next_change_of_key()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, [1.09m, 1.09m, 1.09m, 1.09m]);
        SessionId id = session.SessionId;
        await PromptAsync(session, 3);
        decimal reached = Average(await bench.EventsAsync(id));
        int before = (await bench.EventsAsync(id)).Count;

        await bench.CrashAndRestartAsync();
        bench.Options = bench.Options with { ModelProfile = "another" };
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("again", Ct);

        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        Assert.Equal(new ContextCalibrated(after.OfType<TurnStarted>().Single().TurnId, 1, (int)(CalibrationRecord.Round(reached) * 10_000m)), Assert.Single(after.OfType<ContextCalibrated>()));
        Assert.Equal(RebaseReason.Resumed, Assert.Single(after.OfType<ContextRebased>()).Reason);
        Assert.InRange(reached, 1.03m, 1.06m);
    }

    [Fact]
    public async Task A_resumed_session_keeps_its_factor_and_does_not_rebase_for_it()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, [1.75m, 1.15m, 1.15m, 1.15m]);
        SessionId id = session.SessionId;
        await PromptAsync(session, 3);
        Sha256Digest? key = (await bench.Reader.FindSessionAsync(id, Ct))!.ContextKey;
        int before = (await bench.EventsAsync(id)).Count;

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("again", Ct);

        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        Assert.Empty(after.OfType<ContextCalibrated>());
        Assert.Empty(after.OfType<ContextRebased>());
        Assert.Equal(key, Assert.Single(after.OfType<ContextCompiled>()).Compile!.Key);
    }

    [Fact]
    public async Task A_session_that_does_not_calibrate_compiles_under_one_and_one_key()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, [1.75m, 1.75m, 1.75m], calibrate: false);

        await PromptAsync(session, 3);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<ContextCalibrated>());
        Assert.Empty(events.OfType<ContextRebased>());
        Assert.Single(events.OfType<ContextCompiled>().Select(static compiled => compiled.Compile!.Key).Distinct());
    }

    [Fact]
    public async Task A_calibrating_session_takes_no_calibration_factor_from_its_options()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { CalibrateTokens = true, Context = bench.Options.Context with { Calibration = 1.1m } };

        await Assert.ThrowsAsync<ArgumentException>(bench.StartSessionAsync);
    }

    private static async Task<SessionActor> StartAsync(KernelBench bench, decimal[] samples, bool calibrate = true)
    {
        var model = new CountingModel(samples);
        bench.ModelOverride = model;
        bench.Options = bench.Options with { CalibrateTokens = calibrate };
        SessionActor session = await bench.StartSessionAsync();
        model.Journal = () => bench.EventsAsync(session.SessionId);
        return session;
    }

    private static async Task PromptAsync(SessionActor session, int prompts)
    {
        for (int prompt = 1; prompt <= prompts; prompt++)
        {
            await session.PromptAsync($"prompt {prompt}", Ct);
        }
    }

    /// <summary>The session's moving average, as its journal makes it.</summary>
    private static decimal Average(IReadOnlyList<EventPayload> events)
    {
        var record = new CalibrationRecord();
        foreach (EventPayload payload in events)
        {
            record.Apply(payload);
        }

        return record.Average;
    }

    /// <summary>
    /// A model that counts each request's input as its sample times the heuristic estimate: the journaled estimate of the
    /// request over the factor it was compiled under, rounded.
    /// </summary>
    private sealed class CountingModel(decimal[] samples) : IModelProvider<ModelRequest, ModelEvent>
    {
        private int _answered;

        public Func<Task<IReadOnlyList<EventPayload>>>? Journal { get; set; }

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            IReadOnlyList<EventPayload> events = await Journal!();
            // The heuristic estimate: the journaled one less the correction of its anchor (audit 2026-12-02, V13), which is the count before.
            ContextCompiled last = events.OfType<ContextCompiled>().Last();
            long estimate = last.Stats.EstimatedTokens - (last.Compile?.Correction ?? 0);
            decimal used = events.OfType<ContextCalibrated>().LastOrDefault() is { } calibrated ? calibrated.FactorTenThousandths / 10_000m : 1m;
            decimal sample = samples[_answered++];
            yield return new TextDelta("Done.");
            yield return new Usage((int)Math.Round(sample * estimate / used), 5);
            yield return new Stop(StopReason.EndTurn);
        }
    }
}
