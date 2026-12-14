using System.Globalization;
using System.Runtime.CompilerServices;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The context invariants end to end, through the kernel, a real journal and its blob store (audit 2026-12-02): generated sessions of
/// reads of every size, missing files, overflows of the provider's context and summarising compactions, restarted between turns and
/// moved to other windows. After every turn every request the model was sent is put together again from the journal byte for byte
/// (I6), none was larger than its window allowed (I4), and the journal verifies.
/// </summary>
public sealed class JournalPropertyTests
{
    private const string Replay = "(20261203,777)";
    private static readonly int[] Windows = [32_000, 48_000, 90_000, 200_000];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Property(MaxTest = 10, Replay = Replay, Arbitrary = [typeof(SessionCaseArbitrary)])]
    public async Task Every_request_of_a_generated_session_is_put_together_again_and_fits_its_window(SessionCase session)
    {
        var dice = new SessionDice(session.Seed);
        var model = new DiceModel(dice);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        for (int file = 0; file < 12; file++)
        {
            bench.Tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{file}.txt")] = dice.ResultText();
        }

        var windows = new List<(int Compiles, int Window)>();
        bench.Options = bench.Options with { Context = new CompilerOptions(Windows[dice.Next(0, Windows.Length)]) };
        SessionActor actor = await bench.StartSessionAsync();
        Domain.Ids.SessionId id = actor.SessionId;
        int turns = dice.Next(2, 5);
        for (int turn = 0; turn < turns; turn++)
        {
            if (turn > 0 && dice.Chance(2))
            {
                // A restart, now and then under another window.
                await bench.CrashAndRestartAsync();
                bench.Options = dice.Chance(2) ? bench.Options with { Context = new CompilerOptions(Windows[dice.Next(0, Windows.Length)]) } : bench.Options;
                actor = await bench.OpenSessionAsync(id);
                await actor.ResumeAsync(Ct);
            }

            windows.Add(((await bench.EventsAsync(id)).OfType<ContextCompiled>().Count(), bench.Options.Context.WindowTokens));
            await actor.PromptAsync($"Turn {turn}: " + dice.Text(dice.Next(10, 300)), Ct);
            await AssertReplayedAsync(bench, model, id, windows, session.Seed);
        }
    }

    private static async Task AssertReplayedAsync(KernelBench bench, DiceModel model, Domain.Ids.SessionId id, List<(int Compiles, int Window)> windows, int seed)
    {
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
        Assert.True(replayed.Count == model.Requests.Count, string.Create(CultureInfo.InvariantCulture, $"seed {seed}: {model.Requests.Count} requests sent, {replayed.Count} put together"));
        for (int at = 0; at < replayed.Count; at++)
        {
            IReadOnlyList<string> differences = RequestBytes.Differences(model.Requests[at], replayed[at].Request!);
            Assert.True(differences.Count == 0, string.Create(CultureInfo.InvariantCulture, $"seed {seed}, request {at + 1}: {string.Join(", ", differences)}"));
        }

        ContextCompiled[] compiled = [.. (await bench.EventsAsync(id)).OfType<ContextCompiled>()];
        for (int at = 0; at < compiled.Length; at++)
        {
            int window = windows.Last(entry => entry.Compiles <= at).Window;
            long used = compiled[at].Stats.EstimatedTokens + bench.Options.MaxOutputTokens + ContextBudget.Margin(window);
            Assert.True(used <= window, string.Create(CultureInfo.InvariantCulture, $"seed {seed}, request {at + 1}: {used} tokens with the answer and the margin, in a window of {window}"));
        }

        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    /// <summary>A model that reads, one or two files at a time, says it is done, now and then overflows, and summarises when asked.</summary>
    private sealed class DiceModel(SessionDice dice) : IModelProvider<ModelRequest, ModelEvent>
    {
        private readonly List<ModelRequest> _requests = [];
        private int _calls;
        private bool _overflowed;

        /// <summary>Every request that was not a summary request, in order.</summary>
        public List<ModelRequest> Requests => _requests;

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            IReadOnlyList<ModelEvent> events;
            if (CompactingModel.IsSummaryRequest(request))
            {
                events = CompactionTests.Summary("Read the files.");
            }
            else
            {
                _requests.Add(request);
                events = Next();
            }

            foreach (ModelEvent one in events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return one;
            }

            await Task.CompletedTask;
        }

        private IReadOnlyList<ModelEvent> Next()
        {
            if (!_overflowed && dice.Chance(15))
            {
                _overflowed = true;
                return [new Error(ErrorClass.Capacity, "AG1-PRV-018")];
            }

            if (dice.Chance(4))
            {
                return ModelScript.Say("Done: " + dice.Text(dice.Next(5, 200)));
            }

            (string, string, string)[] calls = [.. Enumerable.Range(0, dice.Next(1, 3)).Select(_ => ("c" + (++_calls).ToString(CultureInfo.InvariantCulture), "read", "{\"path\":\"f" + dice.Next(0, 14).ToString(CultureInfo.InvariantCulture) + ".txt\"}"))];
            return ModelScript.Call(calls);
        }
    }
}
