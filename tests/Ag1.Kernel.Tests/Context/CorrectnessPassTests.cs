using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// The correctness pass of the context audit of 2026-12-02 where no audit test covered it: a head that leaves the conversation too
/// little room is refused (V4); reasoning is never kept after bytes that changed and leaves only from the front (V6); and an activated
/// compaction survives a change of model, which changes the configuration key (V9).
/// </summary>
public sealed class CorrectnessPassTests
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_profile_whose_head_is_more_than_half_its_target_is_refused_before_anything_is_sent_and_says_so()
    {
        var record = new SessionRecord(new SessionId(1));
        var assembler = new ContextAssembler(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), new KernelOptions(BoundaryKey) { Context = new CompilerOptions(16_000) }, cold: false);
        assembler.Record(record, new TurnId(1));
        assembler.AddPrompt("Hello.");
        assembler.Record(record, new TurnId(1));

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => assembler.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []), 8_192, ModelEffort.Medium, new TurnId(1), 1));

        Assert.Equal(ErrorCodes.ContextTooLarge, refused.Code);
        Assert.Contains("more than half of the working target", refused.Message, StringComparison.Ordinal);
        Assert.Contains("choose a model with a larger context window", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Under_pressure_no_answer_keeps_reasoning_after_a_change_and_reasoning_leaves_only_from_the_front()
    {
        // 500 generated conversations, all of them sent before, compiled under every window: what a reasoning block is bound to,
        // everything before it but other reasoning, stands as it was sent wherever an answer keeps its reasoning (audit 2026-12-02, V6).
        // Reasoning that R3 takes off the front of the conversation changes nothing a later block is bound to; a stub, a payload
        // reference, a pruned round or a marker does, and every answer after it loses its reasoning.
        int[] windows = [8_000, 20_000, 60_000, 200_000];
        int checkedAnswers = 0;
        for (int seed = 1; seed <= 500; seed++)
        {
            Branches branch = Branches.Generate(seed, turns: 1 + (seed % 12));
            CompileOptions options = Branches.Options(windows[seed % windows.Length], admitted: branch.Items.Count);
            CompileResult result = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options);
            ModelMessage[] projection = [.. result.Projection];
            for (int at = 0; at < projection.Length; at++)
            {
                if (projection[at] is not AssistantMessage answer || !answer.Blocks.Any(static block => block is ThinkingBlock or OpaqueBlock))
                {
                    continue;
                }

                checkedAnswers++;
                Assert.True(at < branch.Items.Count, $"seed {seed}: an answer that keeps its reasoning stands after more messages than it was written after");
                for (int before = 0; before < at; before++)
                {
                    Assert.True(string.Equals(Bound(projection[before]), Bound(branch.Items[before].Written), StringComparison.Ordinal), $"seed {seed}: message {before + 1} changed before an answer that keeps its reasoning, message {at + 1}");
                }
            }
        }

        Assert.True(checkedAnswers > 100, checkedAnswers.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task An_activated_compaction_survives_a_change_of_model_and_its_summary_is_shown_once()
    {
        var model = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await CompactionTests.BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the files.", Ct);
        CompactionActivated activated = (await bench.EventsAsync(session.SessionId)).OfType<CompactionActivated>().Last();
        int before = (await bench.EventsAsync(session.SessionId)).Count;

        // The owner switches the session to another model: another configuration key.
        await bench.CrashAndRestartAsync();
        bench.Options = bench.Options with { Model = "another-model" };
        var after = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), _ => ModelScript.Say("Switched."));
        bench.ModelOverride = after;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("go on", Ct);

        EventPayload[] events = [.. (await bench.EventsAsync(session.SessionId)).Skip(before)];
        Assert.Contains(events.OfType<ContextRebased>(), static rebased => rebased.Key is not null);
        Assert.Empty(events.OfType<CompactionActivated>());
        ModelRequest next = after.Requests[0];
        string[] markers = [.. next.Messages.OfType<UserMessage>().Select(static message => message.Text).Where(static text => text.Contains("are summarised below", StringComparison.Ordinal))];
        Assert.Single(markers);
        Assert.Contains($"[Messages 1-{activated.CutSeq} of this conversation", next.Messages.OfType<UserMessage>().First().Text, StringComparison.Ordinal);
        Assert.Single(next.Messages.OfType<UserMessage>(), static message => string.Equals(message.Text, "Read the files.", StringComparison.Ordinal));
        Assert.DoesNotContain(next.Messages.OfType<ToolResultMessage>(), static result => result.Content.Contains(new string('a', 200), StringComparison.Ordinal));

        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        Assert.Empty(RequestBytes.Differences(next, replayed[^1].Request!));
    }

    /// <summary>A message as a reasoning block after it is bound to it: everything but reasoning.</summary>
    private static string Bound(ModelMessage message) => message is AssistantMessage answer
        ? Convert.ToBase64String(ModelCodec.EncodeMessage(new AssistantMessage([.. answer.Blocks.Where(static block => block is not (ThinkingBlock or OpaqueBlock))])))
        : Convert.ToBase64String(ModelCodec.EncodeMessage(message));
}
