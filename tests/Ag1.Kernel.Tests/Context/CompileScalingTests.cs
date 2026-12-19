using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Audit 2026-12-02, V12: a compile is near-linear in the length of the conversation, steady (below pressure, an admitted prefix,
/// a round appended) and canonical (a changed configuration key over a long recorded history, under pressure). Measure the work
/// as the conversation grows from 2,000 to 20,000 messages, including the complete archive and journal. Count the forms worded
/// per compile, which a steady compile keeps to the messages that are new, and the ratio of the medians, which a quadratic compile
/// puts near 100 and a linear one near 10. The measured medians are written to <c>artifacts/perf</c> for the report.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class CompileScalingTests
{
    private const int Small = 2_000;
    private const int Large = 20_000;
    private const int Runs = 7;

    /// <summary>A linear compile grows about tenfold from 2,000 to 20,000 messages; a quadratic one about a hundredfold.</summary>
    private const double MostGrowth = 35;

    // The shorter R4 markers keep 21 more rounds in view (673 messages, up from 589). The archive nevertheless grows from
    // 1,328 to 19,328 messages (0.6 to 9 MB). Reducing a small compile to a few milliseconds makes
    // a wall-clock ratio below the growth in input a poor sole arbiter. Retain that guard for slow
    // runs. A faster run must finish the entire large compile inside 100 ms and remain near-linear.
    // For both routes require sub-ninefold allocation growth AND fixed memory ceilings, which do not
    // depend on CPU speed, JIT tiers or stop-the-world pauses. Always record which timing test passed.
    private const double QuickMilliseconds = 100;
    private const int MiB = 1024 * 1024;
    private const int MaxAllocationGrowth = 9;
#if DEBUG
    private const double MostCanonicalGrowth = 20;
#else
    private const double MostCanonicalGrowth = 9;
#endif

    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];
    private static readonly TurnId Turn = new(7);
    private static readonly ContextTail Tail = new(SessionMode.Interactive, Tainted: false, []);
    private static readonly string Output = string.Concat(Enumerable.Range(0, 20).Select(static line => $"line {line}: some output of a tool, of an ordinary length\n"));

    [Fact]
    public void A_steady_compile_grows_linearly_and_words_only_what_is_new()
    {
        (double small, int smallWorded) = Steady(Small);
        (double large, int largeWorded) = Steady(Large);
        Report("context-steady.txt", small, large);

        // A steady compile words the forms of the round it appended and nothing of the history before it.
        Assert.True(largeWorded <= smallWorded + 4, string.Create(CultureInfo.InvariantCulture, $"a steady compile worded {smallWorded} forms at {Small} messages and {largeWorded} at {Large}"));
        Assert.True(large / Math.Max(small, 0.05) < MostGrowth, string.Create(CultureInfo.InvariantCulture, $"a steady compile took {small:F2} ms at {Small} messages and {large:F2} ms at {Large}"));
    }

    [Fact]
    public async Task A_canonical_compile_under_pressure_grows_linearly()
    {
        Sample small = await CanonicalAsync(Small);
        Sample large = await CanonicalAsync(Large);
        double growth = large.Milliseconds / Math.Max(small.Milliseconds, 0.05);
        bool scaled = growth < MostCanonicalGrowth;
        bool quick = large.Milliseconds < QuickMilliseconds && growth < MostGrowth;
        string timing = scaled ? "ratio" : quick ? "under_100ms" : "failed";
        string details = string.Create(CultureInfo.InvariantCulture, $"growth={growth:F2}\ntiming_path={timing}\nallocated_bytes_{Small}={small.Bytes}\nallocated_bytes_{Large}={large.Bytes}\n");
        Report("context-canonical.txt", small.Milliseconds, large.Milliseconds, details);
        Assert.InRange(small.Bytes, 1L, 4L * MiB);
        Assert.InRange(large.Bytes, 1L, 24L * MiB);
        Assert.True(large.Bytes < MaxAllocationGrowth * small.Bytes, string.Create(CultureInfo.InvariantCulture, $"canonical allocation grew from {small.Bytes} to {large.Bytes} bytes"));
        Assert.True(scaled || quick, string.Create(CultureInfo.InvariantCulture, $"a canonical compile took {small.Milliseconds:F2} ms at {Small} messages and {large.Milliseconds:F2} ms at {Large}"));
    }

    private sealed record Sample(double Milliseconds, long Bytes);

    /// <summary>The median time of a steady compile over <paramref name="messages"/> messages, and the forms the last one worded.</summary>
    private static (double Milliseconds, int Worded) Steady(int messages)
    {
        var renderer = new CountingRenderer();
        var record = new SessionRecord(new SessionId(1));
        var options = new KernelOptions(BoundaryKey) { Context = new CompilerOptions(WindowTokens: 40_000_000, Cap: 20_000_000), Renderer = renderer };
        var assembler = new ContextAssembler(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), options, cold: false);
        History(assembler, messages);
        assembler.Record(record, Turn);
        assembler.Send(assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 1), record);
        double[] milliseconds = new double[Runs];
        int worded = 0;
        for (int run = 0; run < Runs; run++)
        {
            AddRound(assembler, messages + run, Output);
            assembler.Record(record, Turn);
            renderer.Worded = 0;
            long started = TimeProvider.System.GetTimestamp();
            CompiledContext compiled = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, run + 2);
            milliseconds[run] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            worded = renderer.Worded;
            Assert.False(compiled.Compiled.Compile!.Rebase);
            assembler.Send(compiled, record);
        }

        return (Median(milliseconds), worded);
    }

    /// <summary>The median time of the canonical compile of <paramref name="messages"/> recorded messages under a key that changed.</summary>
    private static async Task<Sample> CanonicalAsync(int messages)
    {
        var record = new SessionRecord(new SessionId(1));
        var blobs = new MemoryBlobs();
        var ids = new SequentialIdSource();
        var first = new KernelOptions(BoundaryKey) { Context = new CompilerOptions(WindowTokens: 40_000_000, Cap: 20_000_000) };
        var assembler = new ContextAssembler(record, ToolCatalog.CreateDefault(), ids, first, cold: false);
        History(assembler, messages);
        Store(blobs, assembler.Record(record, Turn).Blobs);
        CompiledContext sent = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 1);
        Store(blobs, sent.Pending.Blobs);
        assembler.Send(sent, record);

        // Another window is another key: the next compile is canonical, and far over its target.
        var second = first with { Context = new CompilerOptions(WindowTokens: 120_000) };
        StoredConversation stored = await RecordedHistory.LoadAsync(record, blobs, CancellationToken.None);
        double[] milliseconds = new double[Runs];
        long[] allocations = new long[Runs];
        CompiledContext? last = null;
        for (int run = 0; run < Runs; run++)
        {
            var rekeyed = new ContextAssembler(record, ToolCatalog.CreateDefault(), ids, second, cold: false);
            rekeyed.Load(stored);
            rekeyed.Admit(record.Messages.Count);
            long initialBytes = GC.GetAllocatedBytesForCurrentThread();
            long started = TimeProvider.System.GetTimestamp();
            CompiledContext compiled = rekeyed.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 2);
            milliseconds[run] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            allocations[run] = GC.GetAllocatedBytesForCurrentThread() - initialBytes;
            Assert.True(compiled.Compiled.Compile!.Rebase);
            Assert.Equal(last?.Digest ?? compiled.Digest, compiled.Digest);
            last = compiled;
        }

        VerifyHistory(stored, last!);
        Array.Sort(allocations);
        return new Sample(Median(milliseconds), allocations[Runs / 2]);
    }

    // Outside the timed region, reconstruct the archive without the restored-byte cache and
    // compare the entire journal sequence and request. Skipping work cannot buy a faster pass.
    private static void VerifyHistory(StoredConversation stored, CompiledContext compiled)
    {
        CompileResult result = compiled.Result!;
        int messages = stored.Messages.Count;
        int archived = messages - 672;
        Assert.Equal(673, result.Projection.Count);
        Assert.Equal(messages - 505, result.Reductions.Count);
        Assert.Equal(archived, result.Reductions.Count(static entry => entry.Rung == Rung.SegmentArchived));
        Archive archive = Assert.Single(result.Markers).Archive!;
        Archive expected = Archive.Of("check", Archive.Custody, 1,
            stored.Messages.Take(archived).Select(static message => Archive.Line(message.Seq, message.Message)));
        Assert.Equal(expected.Digest, archive.Digest);
        Assert.True(expected.Content.AsSpan().SequenceEqual(archive.Content));
        Assert.Equal(result.Reductions.Select(static entry => entry.Seq).Order(),
            compiled.Events.OfType<ContextReduced>().SelectMany(static change => change.Entries).Select(static entry => entry.MessageSeq));
        // Full materialization with CountingRenderer (no optimized measurement) is the reference.
        string expectedDigest = messages == Small
            ? "sha256:eb7fed5f15b61c08ccce1ea93345909a82fe9524c814309d7a7c874a223c00a3"
            : "sha256:27ccac7689baa75ea40ef7271fb3b0e60f1445517bb6db9a693cb7771e8b259f";
        Assert.Equal(expectedDigest, compiled.Digest.ToString(), StringComparer.Ordinal);
    }

    private static void Store(MemoryBlobs blobs, IEnumerable<byte[]> contents)
    {
        foreach (byte[] content in contents)
        {
            blobs.Put(content);
        }
    }

    /// <summary>A session of <paramref name="messages"/> messages: turns of a prompt, a call, its result and a closing answer.</summary>
    private static void History(ContextAssembler assembler, int messages)
    {
        for (int at = 0; at < messages / 4; at++)
        {
            assembler.AddPrompt($"Prompt {at}: please look at the next file.");
            AddRound(assembler, at, Output);
            assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("Done with that one.")]));
        }
    }

    private static void AddRound(ContextAssembler assembler, int at, string output)
    {
        using JsonDocument arguments = JsonDocument.Parse($$"""{"path":"src/file{{at}}.txt"}""");
        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("I will read it."), new ToolCallBlock($"call{at}", "read", arguments.RootElement.Clone())]));
        assembler.AddToolResult(
            $"call{at}",
            new ToolResult(Envelope.ToolSource("read"), new OperationId((UInt128)(at + 1)), output, IsError: false) { Tool = "read", BudgetBytes = 56 * 1024, Receipt = Sha256Digest.Compute("a stored blob"u8) });
    }

    private static double Median(double[] milliseconds)
    {
        Array.Sort(milliseconds);
        return milliseconds[milliseconds.Length / 2];
    }

    private static void Report(string file, double small, double large, string details = "")
    {
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        string text = string.Create(CultureInfo.InvariantCulture, $"median_ms_{Small}={small:F3}\nmedian_ms_{Large}={large:F3}\n");
        text += details;
        File.WriteAllText(Path.Combine(directory, file), text);
        TestContext.Current.SendDiagnosticMessage(file + ": " + text.ReplaceLineEndings(" "));
    }

    /// <summary>This build's renderer, counting the forms it words.</summary>
    private sealed class CountingRenderer : IFormRenderer
    {
        public int Worded { get; set; }

        public Kernel.Turns.ModelResponse Answer(IReadOnlyList<ModelEvent> events) => FormRenderer.Default.Answer(events);

        public ToolResultMessage Result(string toolCallId, string source, OperationId? operationId, string content, bool isError, string boundary) =>
            FormRenderer.Default.Result(toolCallId, source, operationId, content, isError, boundary);

        public ModelMessage? Reduce(BranchItem item, Rung rung, string boundary)
        {
            Worded++;
            return FormRenderer.Default.Reduce(item, rung, boundary);
        }

        public UserMessage Catalog(int rounds, long bytes, string? archiveId, string boundary)
        {
            Worded++;
            return FormRenderer.Default.Catalog(rounds, bytes, archiveId, boundary);
        }

        public UserMessage Custody(string stretches, string? archiveId, string boundary)
        {
            Worded++;
            return FormRenderer.Default.Custody(stretches, archiveId, boundary);
        }

        public UserMessage Summary(CompactionSummary summary, string boundary) => FormRenderer.Default.Summary(summary, boundary);

        public UserMessage Archived(string archiveId, string content, string boundary) => FormRenderer.Default.Archived(archiveId, content, boundary);

        public UserMessage SummaryPart(int part, int parts) => FormRenderer.Default.SummaryPart(part, parts);

        public UserMessage OfferInput(string answerTail) => FormRenderer.Default.OfferInput(answerTail);

        public UserMessage SummaryInstruction(IReadOnlyList<string> required, string? wrong) => FormRenderer.Default.SummaryInstruction(required, wrong);

        public TailMessage Tail(ContextTail tail) => FormRenderer.Default.Tail(tail);
    }
}
