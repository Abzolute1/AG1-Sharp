using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The break-it pass of 2026-12-11, finer than <see cref="BreakItSweepTests"/>: a turn that writes a file and runs a command is cancelled
/// at every await on a port, not only after each journal append: before each append, each blob stored, opened or looked for, each event
/// the model streams, and each tool call. The cancellation is requested just before the awaited call starts, so that call is the first to
/// see it. Each time the journal stays valid, the same session takes the next turn, and nothing is run twice.
/// </summary>
public sealed class AwaitCancelSweepTests
{
    [Fact]
    public async Task A_turn_cancelled_at_any_await_on_a_port_leaves_a_valid_journal_and_the_same_session_takes_the_next_turn()
    {
        int points = await PointsAsync(cancelAt: 0);
        Assert.InRange(points, 20, 2_000);
        var broken = new List<string>();
        for (int cancelAt = 1; cancelAt <= points; cancelAt++)
        {
            string why = await CancelledAtAsync(cancelAt);
            if (why.Length > 0)
            {
                broken.Add($"await {cancelAt} of {points}: {why}");
            }
        }

        Assert.True(broken.Count == 0, string.Join('\n', broken));
    }

    /// <summary>How many awaits on a port the clean turn makes.</summary>
    private static async Task<int> PointsAsync(int cancelAt)
    {
        await using KernelBench bench = await BreakItSweepTests.BenchAsync();
        using var points = new Points(cancelAt);
        Wrap(bench, points);
        SessionActor session = await bench.StartSessionAsync();
        points.Armed = true;
        await session.PromptAsync("Write the file and run the tests.", points.Token);
        return points.Count;
    }

    private static async Task<string> CancelledAtAsync(int cancelAt)
    {
        await using KernelBench bench = await BreakItSweepTests.BenchAsync();
        using var points = new Points(cancelAt);
        Wrap(bench, points);
        SessionActor session = await bench.StartSessionAsync();
        points.Armed = true;
        try
        {
            await session.PromptAsync("Write the file and run the tests.", points.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped where it was.
        }

        points.Armed = false;
        return await BreakItSweepTests.GoesOnAsync(bench, session);
    }

    private static void Wrap(KernelBench bench, Points points)
    {
        bench.WrapWriter = writer => new CancellingWriter(writer, points);
        bench.WrapBlobs = blobs => new CancellingBlobs(blobs, points);
        IModelProvider<ModelRequest, ModelEvent> model = bench.ModelOverride!;
        bench.ModelOverride = new CancellingModel(model, points);
        bench.Tools.BeforeExecute = _ =>
        {
            points.Hit();
            return Task.CompletedTask;
        };
    }

    /// <summary>Counts the awaits of the first turn and cancels at one of them.</summary>
    private sealed class Points(int cancelAt) : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        public bool Armed { get; set; }

        public int Count { get; private set; }

        public CancellationToken Token => _stop.Token;

        public void Hit()
        {
            if (Armed && ++Count == cancelAt)
            {
                _stop.Cancel();
            }
        }

        public void Dispose() => _stop.Dispose();
    }

    private sealed class CancellingWriter(IJournalWriter inner, Points points) : IJournalWriter
    {
        public Epoch Epoch => inner.Epoch;

        public ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
        {
            points.Hit();
            return inner.AppendAsync(batch, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class CancellingBlobs(IBlobStore inner, Points points) : IBlobStore
    {
        public ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken)
        {
            points.Hit();
            return inner.PutAsync(content, cancellationToken);
        }

        public ValueTask<Stream> OpenReadAsync(Sha256Digest digest, CancellationToken cancellationToken)
        {
            points.Hit();
            return inner.OpenReadAsync(digest, cancellationToken);
        }

        public ValueTask<bool> ExistsAsync(Sha256Digest digest, CancellationToken cancellationToken)
        {
            points.Hit();
            return inner.ExistsAsync(digest, cancellationToken);
        }
    }

    private sealed class CancellingModel(IModelProvider<ModelRequest, ModelEvent> inner, Points points) : IModelProvider<ModelRequest, ModelEvent>
    {
        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            points.Hit();
            await foreach (ModelEvent modelEvent in inner.StreamAsync(request, profile, cancellationToken).ConfigureAwait(false))
            {
                points.Hit();
                yield return modelEvent;
            }
        }
    }
}
