using System.Runtime.CompilerServices;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The break-it pass of 2026-12-11: two sessions at once on a local model server that serves one request at a time, as a single-slot
/// llama-server does. The second request waits while the first is answered; neither turn fails for the wait, each session's requests
/// carry only its own conversation, and each runs its own command once.
/// </summary>
public sealed class OneSlotServerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_sessions_on_a_one_slot_server_take_turns_and_neither_sees_the_others_conversation()
    {
        using var server = new OneSlotServer();
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = server;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, call.Arguments.GetProperty("command").GetString() + " ran\n", exitCode: 0));
        SessionActor alpha = await bench.StartSessionAsync();
        SessionActor beta = await bench.StartSessionAsync();

        Kernel.Turns.TurnResult[] results = await Task.WhenAll(alpha.PromptAsync("alpha", Ct), beta.PromptAsync("beta", Ct));

        Assert.Equal([(TurnOutcome.EndTurn, "alpha done"), (TurnOutcome.EndTurn, "beta done")], results.Select(static result => (result.Outcome, result.FinalText)));
        Assert.Equal(1, server.MostAtOnce);
        Assert.True(server.Waited, "the second request never had to wait for the slot");
        Assert.All(server.Requests, request => Assert.False(
            Speaks(request, "alpha") && Speaks(request, "beta"),
            "a request carries both sessions' conversations"));
        Assert.Equal(["echo alpha", "echo beta"], bench.Tools.Calls.Select(static call => System.Text.Json.JsonDocument.Parse(call.ArgsCanonical).RootElement.GetProperty("command").GetString()!).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    private static bool Speaks(ModelRequest request, string word) =>
        request.Messages.OfType<UserMessage>().Any(message => message.Text.Contains(word, StringComparison.Ordinal));

    /// <summary>
    /// A server with one slot: a request waits until the one before it has been answered. The first answer is held until a second
    /// request is waiting, so the two do meet. Each session's prompt is a word; the server runs <c>echo</c> with it, then says it is done.
    /// </summary>
    private sealed class OneSlotServer : IModelProvider<ModelRequest, ModelEvent>, IDisposable
    {
        private readonly SemaphoreSlim _slot = new(1, 1);
        private readonly TaskCompletionSource _secondArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Lock _gate = new();
        private readonly List<ModelRequest> _requests = [];
        private int _arrived;
        private int _inside;

        public int MostAtOnce { get; private set; }

        public bool Waited { get; private set; }

        public IReadOnlyList<ModelRequest> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        public void Dispose() => _slot.Dispose();

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            int arrived;
            lock (_gate)
            {
                _requests.Add(request);
                arrived = ++_arrived;
            }

            if (arrived == 2)
            {
                Waited = _slot.CurrentCount == 0;
                _secondArrived.TrySetResult();
            }

            await _slot.WaitAsync(cancellationToken);
            try
            {
                int inside = Interlocked.Increment(ref _inside);
                MostAtOnce = Math.Max(MostAtOnce, inside);
                if (arrived == 1)
                {
                    await _secondArrived.Task.WaitAsync(cancellationToken);
                }

                foreach (ModelEvent one in Answer(request))
                {
                    yield return one;
                }

                Interlocked.Decrement(ref _inside);
            }
            finally
            {
                _slot.Release();
            }
        }

        private static IReadOnlyList<ModelEvent> Answer(ModelRequest request)
        {
            string word = request.Messages.OfType<UserMessage>().Select(static message => message.Text).First(static text => text.Contains("alpha", StringComparison.Ordinal) || text.Contains("beta", StringComparison.Ordinal)).Contains("alpha", StringComparison.Ordinal) ? "alpha" : "beta";
            return request.Messages.OfType<ToolResultMessage>().Any() ? ModelScript.Say(word + " done") : Call("shell", "{\"command\":\"echo " + word + "\"}");
        }
    }
}
