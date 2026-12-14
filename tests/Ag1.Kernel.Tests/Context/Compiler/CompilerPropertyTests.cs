using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Design spec §7.12.5 over 500 generated conversations with a fixed seed each (AC-4.23 … AC-4.26, for the
/// rungs that exist so far): the same input gives the same bytes and the ledger reproduces them (CV-5); no
/// rung goes down and no entry is repeated (CV-6); a call and its result stay together and an unanswered call
/// is never touched (CV-3); every reduced message names where its original is (CV-2); and below pressure what
/// was sent stays as it was sent (CV-1).
/// </summary>
public sealed class CompilerPropertyTests
{
    private const int Cases = 500;
    private static readonly int[] Windows = [8_000, 20_000, 60_000, 200_000];

    private static IEnumerable<(int Seed, Branches Branch, CompileOptions Options)> Generated() =>
        Enumerable.Range(1, Cases).Select(static seed => (seed, Branches.Generate(seed, turns: 1 + (seed % 12)), Branches.Options(Windows[seed % Windows.Length])));

    private static byte[][] Bytes(IReadOnlyList<ModelMessage> projection) => [.. projection.Select(ModelCodec.EncodeMessage)];

    /// <summary>The stretches of sequence numbers a custody marker names, read back from its text.</summary>
    private static IEnumerable<(long First, long Last)> Archived(string markers)
    {
        const string Lead = "were archived: messages ";
        int at = markers.IndexOf(Lead, StringComparison.Ordinal);
        if (at < 0)
        {
            return [];
        }

        string named = markers[(at + Lead.Length)..markers.IndexOf(". ", at, StringComparison.Ordinal)];
        return named.Split(", ").Select(static stretch => stretch.Split('-')).Select(static ends => (long.Parse(ends[0], System.Globalization.CultureInfo.InvariantCulture), long.Parse(ends[1], System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The markers a compile left, as the journal records them: the next compile is given them, as the assembler gives it the record's (audit
    /// 2026-12-02, V16: a stretch keeps its marker while it stands), so they are part of what a compile is given.
    /// </summary>
    private static CompileOptions After(CompileOptions options, CompileResult result) =>
        options with { Markers = [.. result.Markers.Select(static marker => new MarkerRecord(marker.Kind, marker.BeforeSeq, marker.Form.Encoded.Digest, marker.State))] };

    private static Dictionary<long, Rung> With(IReadOnlyDictionary<long, Rung> ledger, IEnumerable<LedgerEntry> added)
    {
        var next = new Dictionary<long, Rung>(ledger);
        foreach (LedgerEntry entry in added)
        {
            next[entry.Seq] = entry.Rung;
        }

        return next;
    }

    [Fact]
    public void The_same_input_gives_the_same_bytes_and_the_ledger_reproduces_them()
    {
        foreach ((int seed, Branches branch, CompileOptions options) in Generated())
        {
            CompileResult first = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options);
            CompileResult again = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options);
            CompileResult replayed = ContextCompiler.Compile(branch.Items, With(new Dictionary<long, Rung>(), first.Reductions), After(options, first));

            Assert.True(Bytes(first.Projection).Zip(Bytes(again.Projection)).All(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)), $"seed {seed}: two compiles differ");
            Assert.Equal(first.Reductions, again.Reductions);
            Assert.True(replayed.Reductions.Count == 0, $"seed {seed}: the ledger did not reproduce the projection ({replayed.Reductions.Count} more reductions)");
            Assert.True(Bytes(first.Projection).Zip(Bytes(replayed.Projection)).All(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)), $"seed {seed}: the replay differs");
            Assert.Equal(first.Stats.TokensAfter, replayed.Stats.TokensBefore);
        }
    }

    [Fact]
    public void No_rung_goes_down_no_entry_is_repeated_and_every_reduction_saves_tokens()
    {
        foreach ((int seed, Branches branch, CompileOptions options) in Generated())
        {
            CompileResult result = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options);

            Assert.True(result.Reductions.Select(static entry => entry.Seq).Distinct().Count() == result.Reductions.Count, $"seed {seed}: a message was reduced twice in one compile");
            Assert.All(result.Reductions, static entry => Assert.True(entry.Rung > Rung.Verbatim));

            // Compiled on, with a low-water mark of nothing, every entry is for a higher rung than the ledger held.
            Dictionary<long, Rung> ledger = With(new Dictionary<long, Rung>(), result.Reductions);
            CompileResult further = ContextCompiler.Compile(branch.Items, ledger, After(options, result) with { Budget = options.Budget with { LowWater = 0 } });
            Assert.All(further.Reductions, entry => Assert.True(entry.Rung > ledger.GetValueOrDefault(entry.Seq, Rung.Verbatim), $"seed {seed}: the rung of message {entry.Seq} did not go up"));
            Assert.True(result.Stats.TokensAfter <= result.Stats.TokensBefore, $"seed {seed}: the projection grew");
            Assert.Equal(result.Reductions.Count, result.Stats.ReducedTo.Values.Sum());
            Assert.Equal(Math.Max(0, options.FixedTokens + result.Stats.TokensAfter + result.Stats.Correction - options.Budget.Target), result.Stats.OverTargetTokens);
        }
    }

    [Fact]
    public void Under_pressure_the_history_is_at_the_low_water_mark_or_nothing_that_may_be_stubbed_is_left()
    {
        int pressured = 0;
        foreach ((int seed, Branches branch, CompileOptions options) in Generated())
        {
            CompileResult result = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options);
            if (options.FixedTokens + result.Stats.TokensBefore <= options.Budget.Target)
            {
                // Below pressure only a result above its tool's budget, or above a quarter of the target (audit 2026-12-02, V4), is stubbed;
                // and one large enough for its tool's threshold is shaped as it arrives (context pass 2B).
                Assert.True(result.Reductions.All(entry => branch.Items.OfType<ResultItem>().Any(item => item.Seq == entry.Seq && (item.Shaped || ContextCompiler.Bytes(item) > item.BudgetBytes || options.Budget.EstimateTokens(Projected.UnitsOf(item.Written)) > options.Budget.ResultCap))), $"seed {seed}: reduced below pressure");
                continue;
            }

            pressured++;
            bool atLowWater = options.FixedTokens + result.Stats.TokensAfter <= options.Budget.LowWater;
            CompileResult more = ContextCompiler.Compile(branch.Items, With(new Dictionary<long, Rung>(), result.Reductions), After(options, result) with { Budget = options.Budget with { LowWater = 0 } });
            Assert.True(atLowWater || more.Reductions.Count == 0, $"seed {seed}: stopped above the low-water mark with {more.Reductions.Count} messages still reducible");
        }

        Assert.InRange(pressured, Cases / 10, Cases);
    }

    [Fact]
    public void A_call_and_its_result_stay_together_and_every_reduced_message_names_where_its_original_is()
    {
        foreach ((int seed, Branches branch, CompileOptions options) in Generated())
        {
            byte[][] written = [.. branch.Items.Select(static item => ModelCodec.EncodeMessage(item.Written))];
            CompileResult result = ContextCompiler.Compile(branch.Items, new Dictionary<long, Rung>(), options with { Budget = options.Budget with { LowWater = 0 } });

            // Reducing never touches a message as it was written: the bytes the model was first sent stay what they were.
            Assert.True(branch.Items.Select(static item => ModelCodec.EncodeMessage(item.Written)).Zip(written).All(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)), $"seed {seed}: a message as written changed");

            string[] calls = [.. result.Projection.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Select(static call => call.Id)];
            string[] results = [.. result.Projection.OfType<ToolResultMessage>().Select(static message => message.ToolCallId)];
            Assert.True(calls.Order(StringComparer.Ordinal).SequenceEqual(results.Order(StringComparer.Ordinal), StringComparer.Ordinal), $"seed {seed}: a call or a result stands alone");

            // Whatever a tool returned, as written or as a stub, stands inside the envelope (SI-06).
            Assert.All(result.Projection.OfType<ToolResultMessage>(), static message => Assert.True(
                message.Content.StartsWith("<untrusted source=\"", StringComparison.Ordinal) && message.Content.EndsWith($"</untrusted boundary=\"{Branches.Boundary}\">", StringComparison.Ordinal)));
            string markers = string.Concat(result.Projection.OfType<UserMessage>().Select(static message => message.Text + "\n"));
            foreach (LedgerEntry entry in result.Reductions)
            {
                BranchItem item = branch.Items.Single(candidate => candidate.Seq == entry.Seq);
                if (entry.Rung >= Rung.SegmentArchived)
                {
                    // Archived: the custody marker names a stretch of sequence numbers that holds it; the journal has the rest.
                    Assert.True(Archived(markers).Any(stretch => stretch.First <= entry.Seq && entry.Seq <= stretch.Last), $"seed {seed}: archived message {entry.Seq} is in no named stretch");
                }
                else if (entry.Rung == Rung.RoundPruned)
                {
                    Assert.True(markers.Contains("lossless externalization, not evidence deletion", StringComparison.Ordinal), $"seed {seed}: a round was pruned without the catalog marker");
                }
                else if (item is ResultItem stored)
                {
                    // A stub or an evicted marker: it names the artifact, and the artifact holds the original.
                    string shown = result.Projection.OfType<ToolResultMessage>().Single(message => string.Equals(message.ToolCallId, stored.CallId, StringComparison.Ordinal)).Content;
                    Assert.True(shown.Contains("artifact: " + stored.Stored!.ArtifactId, StringComparison.Ordinal), $"seed {seed}: a reduced result does not name its artifact");

                    // What the model saw is the result as written, and that is never altered: the artifact holds
                    // exactly the text that stands inside it.
                    Assert.Equal(stored.Stored.Text, branch.Stored[stored.Stored.ArtifactId]);
                    Assert.True(stored.Message.Content.Contains(stored.Stored.Text!, StringComparison.Ordinal), $"seed {seed}: the artifact of message {entry.Seq} does not hold the text the model was shown");
                }
                else if (item is AssistantItem answer)
                {
                    foreach (ToolCallBlock original in answer.Message.Blocks.OfType<ToolCallBlock>().Where(call => Projector.HasStoredPayload(answer, call)))
                    {
                        ToolCallBlock projected = result.Projection.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Single(call => string.Equals(call.Id, original.Id, StringComparison.Ordinal));
                        Assert.Equal(original.Arguments.GetRawText(), branch.Stored[projected.Arguments.GetProperty("payloadArtifact").GetString()!]);
                    }
                }
            }
        }
    }

    /// <summary>
    /// X5 (audit 2026-12-02): in a pressure rebase the first message that changed is as late as the reductions needed allow. A stub (R1) or an
    /// evicted line (R4) is taken there only once every message after it, outside the protected window, that the same rung could take has
    /// been taken: R1, R4 and R5 work from the newest back, so the oldest bytes, the longest prefix a provider holds, change last. (R3 must
    /// take reasoning from the front and R6 archives whole turns oldest first, by design; a result above its tool's budget is stored wherever
    /// it stands.)
    /// </summary>
    [Fact]
    public void In_a_pressure_rebase_nothing_newer_that_the_same_rung_could_take_is_left_before_an_older_message_is_changed()
    {
        int checkedRebases = 0;
        foreach ((int seed, Branches branch, CompileOptions options) in Generated().Where(static generated => generated.Seed % 5 == 0))
        {
            var ledger = new Dictionary<long, Rung>();
            int admitted = 0;
            CompileOptions carried = options;
            foreach (int length in Enumerable.Range(1, branch.Items.Count).Where(length => branch.Items[length - 1] is AssistantItem { Message.Blocks: [.., TextBlock] } or ResultItem))
            {
                List<BranchItem> soFar = [.. branch.Items.Take(length)];
                CompileResult result = ContextCompiler.Compile(soFar, ledger, carried with { Admitted = admitted });
                Dictionary<long, Rung> after = With(ledger, result.Reductions);
                LedgerEntry? first = result.Reductions.Where(entry => entry.Seq <= soFar[Math.Max(0, admitted - 1)].Seq && admitted > 0).OrderBy(static entry => entry.Seq).FirstOrDefault();
                if (result.Stats.Rebase && first is { Rung: Rung.ResultStub or Rung.MetadataEvicted } && soFar.Single(item => item.Seq == first.Seq) is ResultItem changed
                    && ContextCompiler.Bytes(changed) <= changed.BudgetBytes && options.Budget.EstimateTokens(Projected.UnitsOf(changed.Written)) <= options.Budget.ResultCap)
                {
                    checkedRebases++;
                    int protectedFrom = ProtectedFrom(soFar);
                    foreach (ResultItem newer in soFar.Take(protectedFrom).OfType<ResultItem>().Where(item => item.Seq > first.Seq && item is { Leased: false, Stored: not null }))
                    {
                        Rung rung = after.GetValueOrDefault(newer.Seq);
                        bool taken = first.Rung == Rung.ResultStub ? rung >= Rung.ResultStub || ContextCompiler.Bytes(newer) < ContextCompiler.ResultStubBytes : rung is >= Rung.MetadataEvicted or Rung.Verbatim;
                        Assert.True(taken, $"seed {seed}, length {length}: message {first.Seq} went to {first.Rung} while the newer message {newer.Seq} stands at {rung}");
                    }
                }

                (ledger, admitted, carried) = (after, length, After(options, result));
            }
        }

        Assert.True(checkedRebases > 0, "no rebase took a stub or an evicted line where the order could be checked");
    }

    /// <summary>Where the protected window under pressure begins: the last user message, or the third answer from the end when that is earlier.</summary>
    private static int ProtectedFrom(List<BranchItem> items)
    {
        int lastUser = items.FindLastIndex(static item => item is UserItem);
        int[] answers = [.. items.Select(static (item, index) => (item, index)).Where(static pair => pair.item is AssistantItem).Select(static pair => pair.index)];
        int from = answers.Length == 0 ? Math.Max(lastUser, 0) : answers[Math.Max(0, answers.Length - 3)];
        return Math.Min(from, lastUser < 0 ? from : lastUser);
    }

    [Fact]
    public void Request_after_request_what_was_sent_stays_as_it_was_sent_unless_the_compile_says_it_rebased()
    {
        int rebases = 0;
        foreach ((int seed, Branches branch, CompileOptions options) in Generated().Where(static generated => generated.Seed % 5 == 0))
        {
            var ledger = new Dictionary<long, Rung>();
            byte[][] sent = [];
            int admitted = 0;
            CompileOptions carried = options;

            // One request after each answer of the conversation, as a session makes them.
            foreach (int length in Enumerable.Range(1, branch.Items.Count).Where(length => branch.Items[length - 1] is AssistantItem { Message.Blocks: [.., TextBlock] } or ResultItem))
            {
                List<BranchItem> soFar = [.. branch.Items.Take(length)];
                CompileResult result = ContextCompiler.Compile(soFar, ledger, carried with { Admitted = admitted });
                byte[][] now = Bytes(result.Projection);
                bool pressure = options.FixedTokens + result.Stats.TokensBefore > options.Budget.Target;
                int kept = result.Stats.UnchangedPrefix;

                Assert.True(pressure || !result.Stats.Rebase, $"seed {seed}: a rebase below pressure at length {length}");
                Assert.True(result.Stats.Rebase || kept == sent.Length, $"seed {seed}: no rebase, yet only {kept} of {sent.Length} sent messages are said to be unchanged at length {length}");
                Assert.True(kept <= now.Length && sent.Take(kept).Zip(now).All(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)), $"seed {seed}: bytes that were sent changed before index {kept} at length {length}");
                Assert.Equal(result.Stats.Rebase ? kept : -1, result.Stats.FirstChangedIndex);
                rebases += result.Stats.Rebase ? 1 : 0;
                ledger = With(ledger, result.Reductions);
                (sent, admitted, carried) = (now, length, After(options, result));
            }
        }

        Assert.True(rebases > 0, "no generated conversation came under pressure after it had been sent");
    }
}
