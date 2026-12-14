using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec §10.6: compiling a request stays within the context-compile budget, a median of 50 ms for a
/// history of 2,000 messages — below pressure, where nothing is reduced, and under pressure with an admitted
/// prefix, where every request has to make room. The system prompt is the text that was reviewed. The
/// measurements are written to <c>artifacts/perf</c> for the exit reports.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class AssemblyTimeTests
{
    private const int Messages = 2_000;
    private const int Runs = 20;
    private const double BudgetMilliseconds = 50;
    private const int RoundsPerRun = 12;

    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];
    private static readonly TurnId Turn = new(7);
    private static readonly Sha256Digest Stored = Sha256Digest.Compute("a stored blob"u8);
    private static readonly ContextTail Tail = new(SessionMode.Interactive, Tainted: false, []);
    private static readonly string Output = string.Concat(Enumerable.Range(0, 20).Select(static line => $"line {line}: some output of a tool, of an ordinary length\n"));

    [Fact]
    public void A_request_over_2000_messages_is_assembled_within_the_budget()
    {
        // A window so large that the history is far below pressure: this is the cost of projecting, nothing else.
        (ContextAssembler assembler, SessionRecord record) = History(new CompilerOptions(WindowTokens: 4_000_000, Cap: 2_000_000));
        Assert.Equal(Messages, record.Messages.Count);
        double[] milliseconds = new double[Runs];
        for (int run = 0; run < Runs; run++)
        {
            long started = TimeProvider.System.GetTimestamp();
            CompiledContext compiled = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, run + 1);
            milliseconds[run] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            Assert.Equal(Messages + 1, compiled.Request.Messages.Count);
            Assert.Equal(0, compiled.Compiled.Compile!.OverTargetTokens);
            Assert.False(compiled.Compiled.Compile.Rebase);
        }

        Report("P3-context.txt", "context_compile_2000_median_ms", milliseconds);
    }

    [Fact]
    public void A_request_over_2000_messages_under_pressure_with_an_admitted_prefix_is_compiled_within_the_budget()
    {
        (ContextAssembler assembler, SessionRecord record) = History(new CompilerOptions(WindowTokens: 120_000));
        assembler.Send(assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 1), record);
        string longer = string.Concat(Enumerable.Repeat(Output, 3));
        double[] milliseconds = new double[Runs];
        for (int run = 0; run < Runs; run++)
        {
            // Twelve rounds bring more than the room between the low-water mark and the target, so every compile
            // is under pressure; each is small, so the three the window protects leave room to reach the mark.
            for (int round = 0; round < RoundsPerRun; round++)
            {
                AddRound(assembler, Messages + (run * RoundsPerRun) + round, longer);
            }

            // A message is recorded when it is produced, before any request shows it; the compile is what is timed.
            assembler.Record(record, Turn);
            long started = TimeProvider.System.GetTimestamp();
            CompiledContext compiled = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, run + 2);
            milliseconds[run] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            CompileReport report = compiled.Compiled.Compile!;
            Assert.True(report.FixedTokens + report.TokensBefore > report.Target, "the compile was not under pressure");
            Assert.True(report.Rebase);
            Assert.Equal(0, report.OverTargetTokens);
            Assert.True(report.FixedTokens + report.TokensAfter <= report.LowWater);
            assembler.Send(compiled, record);
        }

        Report("P4-context.txt", "context_compile_2000_pressure_median_ms", milliseconds);
    }

    [Fact]
    public void The_system_prompt_is_the_text_that_was_reviewed()
    {
        // Changing the prompt changes every request of every session. This pin makes that a deliberate act. The working habits and
        // batching lines of the second live campaign of 2026-12-04 (row D-P8-72); the working-state lines and the one calm sentence on tool
        // results of the model-seat review (rows D-P8-102 and D-P8-104); the sentence on showing a picture (row D-P8-110) and the build
        // habit that limits one call, never a file's length (row D-P8-113).
        Assert.Equal("sha256:c7af8e2baa46cf8dabee5fde9514ff808b76f77e5e989c22d6486f77fea9a71b", SystemPrompt.Digest.ToString());
    }

    /// <summary>A session with 2,000 messages: 500 turns of a prompt, a call, its result and a closing answer.</summary>
    private static (ContextAssembler Assembler, SessionRecord Record) History(CompilerOptions context)
    {
        var record = new SessionRecord(new SessionId(1));
        var assembler = new ContextAssembler(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), new KernelOptions(BoundaryKey) { Context = context }, cold: false);
        for (int at = 0; at < Messages / 4; at++)
        {
            assembler.AddPrompt($"Prompt {at}: please look at the next file.");
            AddRound(assembler, at, Output);
            assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("Done with that one.")]));
        }

        assembler.Record(record, Turn);
        return (assembler, record);
    }

    private static void AddRound(ContextAssembler assembler, int at, string output)
    {
        using JsonDocument arguments = JsonDocument.Parse($$"""{"path":"src/file{{at}}.txt"}""");
        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("I will read it."), new ToolCallBlock($"call{at}", "read", arguments.RootElement.Clone())]));
        assembler.AddToolResult(
            $"call{at}",
            new ToolResult(Envelope.ToolSource("read"), new OperationId((UInt128)(at + 1)), output, IsError: false) { Tool = "read", BudgetBytes = 56 * 1024, Receipt = Stored });
    }


    private static void Report(string file, string name, double[] milliseconds)
    {
        Array.Sort(milliseconds);
        double median = milliseconds[Runs / 2];
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, file), string.Create(CultureInfo.InvariantCulture, $"{name}={median:F3}\n"));
        Assert.True(median <= BudgetMilliseconds, string.Create(CultureInfo.InvariantCulture, $"compiling took {median:F1} ms at the median"));
    }
}
