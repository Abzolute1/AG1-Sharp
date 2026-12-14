using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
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
/// Design spec §7.12 (configuration key), §7.12.6 rules 1 and 3: the key covers everything besides the
/// conversation that decides a request's bytes; a request under another key than the session's ledger was
/// written under is a rebase that starts from a canonical compile; and a result that shows a file is stubbed
/// with a reference to that file.
/// </summary>
public sealed class ConfigurationKeyTests
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];
    private static readonly KernelOptions Options = new(BoundaryKey);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tools"u8);
    private static readonly Sha256Digest Stored = Sha256Digest.Compute("a stored blob"u8);
    private static readonly TurnId Turn = new(7);
    private static readonly ContextTail Tail = new(SessionMode.Interactive, Tainted: false, []);
    private static readonly string Lines = string.Concat(Enumerable.Range(1, 40).Select(static line => $"{line,6}  a line of a source file, of an ordinary length\n"));

    [Fact]
    public void The_key_is_the_same_for_the_same_configuration_and_differs_with_each_part_of_it()
    {
        Sha256Digest key = Key(Options);

        Assert.Equal(key, Key(new KernelOptions(BoundaryKey)));
        Assert.Equal(key, Key(Options with { MaxOutputTokens = 1, BoundaryKey = new byte[] { 9 } }));
        Assert.NotEqual(key, Key(Options with { ModelProfile = "another" }));
        Assert.NotEqual(key, Key(Options with { Model = "another" }));
        Assert.NotEqual(key, Key(Options with { Context = new CompilerOptions(100_000) }));
        // Changed in this pass (audit 2026-12-02, V9): the calibration factor is no part of the key; a new factor changes estimates only.
        Assert.Equal(key, Key(Options with { Context = Options.Context with { Calibration = 1.1m } }));
        Assert.NotEqual(key, Key(Options with { Provider = Domain.Providers.ProviderProfile.AnthropicDefault }));
        Assert.NotEqual(Key(Options with { Provider = Domain.Providers.ProviderProfile.AnthropicDefault }), Key(Options with { Provider = Domain.Providers.ProviderProfile.AnthropicDefault with { TurnScopedTails = true } }));
        Assert.NotEqual(key, ConfigurationKey.Compute(Options, ContextBudget.From(Options.Context), Sha256Digest.Compute("other tools"u8)));
    }

    [Fact]
    public void Options_that_give_the_same_budget_give_the_same_key()
    {
        // Both ratios are clamped to the same bounds, and 1 and 1.00 are one calibration factor.
        Sha256Digest clamped = Key(Options with { Context = new CompilerOptions(200_000, TargetRatio: 0.99m, LowWaterRatio: 0.99m, Calibration: 1.00m) });

        Assert.Equal(clamped, Key(Options with { Context = new CompilerOptions(200_000, TargetRatio: 0.80m, LowWaterRatio: 0.90m) }));
        Assert.NotEqual(clamped, Key(Options));
    }

    [Theory]
    [InlineData(false, RebaseReason.ConfigurationChanged)]
    [InlineData(true, RebaseReason.Resumed)]
    public void A_request_under_another_key_than_the_ledger_was_written_under_is_a_rebase_from_a_canonical_compile(bool cold, RebaseReason reason)
    {
        var record = new SessionRecord(new SessionId(1));
        ContextAssembler first = Assembler(record, Options, cold: false);
        Fill(first, rounds: 6);
        first.Record(record, Turn);
        CompiledContext before = first.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 1);
        first.Send(before, record);

        ContextAssembler second = Assembler(record, Options with { ModelProfile = "another" }, cold);
        Fill(second, rounds: 6);
        second.Admit(second.Count);
        second.AddPrompt("And now?");
        Assert.Equal(ErrorCodes.ContextBranchInvalid, Assert.Throws<Ag1Exception>(() => second.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 2)).Code);
        PendingRecords joining = second.Record(record, Turn);
        CompiledContext after = second.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 2);

        // Below pressure the first request reduced nothing. The second reduces every result the window does not
        // protect: the window holds the new prompt and the three answers before it, so four results lie outside.
        Assert.Empty(before.Events.OfType<ContextReduced>());
        Assert.False(before.Compiled.Compile!.Rebase);
        ContextRebased rebased = Assert.Single(after.Events.OfType<ContextRebased>());
        Assert.Equal([15L], joining.Recorded.OfType<ContextRecorded>().Single().Messages.Select(static message => message.MessageSeq));
        Assert.Empty(after.Events.OfType<ContextRecorded>());
        Assert.Equal((reason, 0, second.Key), (rebased.Reason, rebased.FirstChangedIndex, rebased.Key!.Value));
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal([Rung.ResultStub, Rung.ResultStub, Rung.ResultStub, Rung.ResultStub], after.Events.OfType<ContextReduced>().Single().Entries.Select(static entry => entry.Rung));
        Assert.Equal((true, 0, second.Key), (after.Compiled.Compile!.Rebase, after.Compiled.Compile.UnchangedPrefix, after.Compiled.Compile.Key));

        second.Send(after, record);
        Assert.False(second.Cold);
        CompiledContext next = second.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 3);
        Assert.Equal([typeof(ContextCompiled)], next.Events.Select(static payload => payload.GetType()));
        Assert.Equal(after.Request.Messages.Count, next.Request.Messages.Count);
    }

    [Fact]
    public void A_stub_for_a_result_that_shows_a_file_names_the_file_and_its_lines()
    {
        var record = new SessionRecord(new SessionId(1));
        // P3's tools: the window is calibrated against their head (see SurfaceCatalog).
        // An answer of at most 4,096 tokens keeps the target of a 16,000-token window at 9,920 (audit 2026-12-02, V4).
        var assembler = new ContextAssembler(record, SurfaceCatalog.OfP3(), new SequentialIdSource(), Options with { Context = new CompilerOptions(16_000), MaxOutputTokens = 4_096 }, cold: false);

        // Enough to be over the target, and little enough that the newest stubs stay in view as stubs.
        Fill(assembler, rounds: 12);
        PendingRecords produced = assembler.Record(record, Turn);

        CompiledContext compiled = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, 1);

        string stub = Assert.IsType<ToolResultMessage>(compiled.Request.Messages.First(static message => message is ToolResultMessage result && result.Content.Contains(StubText.Header, StringComparison.Ordinal))).Content;
        Assert.Contains("source=\"stub:read\"", stub, StringComparison.Ordinal);
        Assert.Matches(@"\nsource: file:src/file\d+\.cs@sha256:[0-9a-f]{64} lines 1-40\n", stub);
        Assert.Matches(@"\nartifact: art_[0-9a-f]{32}\n", stub);
        Assert.Equal(12, produced.Artifacts.OfType<ArtifactRecorded>().Count());
    }

    private static Sha256Digest Key(KernelOptions options) => ConfigurationKey.Compute(options, ContextBudget.From(options.Context, options.MaxOutputTokens), Surface);

    private static ContextAssembler Assembler(SessionRecord record, KernelOptions options, bool cold) =>
        new(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), options, cold);

    /// <summary>One turn: a prompt, then rounds that each read a file of about 2 KiB, then a closing answer.</summary>
    private static void Fill(ContextAssembler assembler, int rounds)
    {
        assembler.AddPrompt("Please look at these files.");
        for (int at = 1; at <= rounds; at++)
        {
            using JsonDocument arguments = JsonDocument.Parse($$"""{"path":"src/file{{at}}.cs"}""");
            assembler.AddAssistant(Turn, new AssistantMessage([new ToolCallBlock($"call{at}", "read", arguments.RootElement.Clone())]));
            assembler.AddToolResult(
                $"call{at}",
                new ToolResult(Envelope.ToolSource("read"), new OperationId((UInt128)at), Lines, IsError: false)
                {
                    Tool = "read",
                    BudgetBytes = 56 * 1024,
                    Receipt = Stored,
                    File = new ResultSource($"src/file{at}.cs", new string('a', 64), 1, 40),
                });
        }

        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("Done.")]));
    }

}
