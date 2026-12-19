using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>A small window with several reads or artifact searches in a single answer.</summary>
public sealed class SmallWindowTests
{
    private const string Hash = "123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0";

    [Theory]
    [InlineData(true, false, false, true, "artifact")]
    [InlineData(true, false, false, true, "grep")]
    [InlineData(true, true, false, false, "artifact")]
    [InlineData(true, false, true, false, "artifact")]
    [InlineData(false, false, false, false, "artifact")]
    public void A_new_page_or_search_can_replace_old_previews_before_it_has_to_be_evicted(bool local, bool appendOnly, bool leased, bool keep, string tool)
    {
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Read these files.")) };
        AddBatch(branch, "read", 14, 12_000);
        var ledger = new Dictionary<long, Rung>();
        for (int index = 2; index < branch.Count; index++)
        {
            var prior = (ResultItem)branch[index];
            branch[index] = prior with { Leased = leased };
            ledger[prior.Seq] = Rung.ResultStub;
        }

        int admitted = branch.Count;
        AddBatch(branch, tool, 1, 2_560);
        var page = (ResultItem)branch[^1];
        if (string.Equals(tool, "artifact", StringComparison.Ordinal))
        {
            branch[^1] = page with { Stored = page.Stored! with { Page = new PageRange(0, 2_560, 12_000) } };
        }

        CompileOptions options = Branches.Options(16_384, admitted) with
        {
            Budget = Branches.Budget(16_384) with { SmallLocalWindow = local },
            Counter = OpenAiCounter.Local,
            Permit = appendOnly ? Ag1.Kernel.Context.Working.RewritePermit.AppendOnly : Ag1.Kernel.Context.Working.RewritePermit.Always,
        };
        CompileResult uncapped = ContextCompiler.Compile(branch, ledger, options);
        CompileOptions fit = options with { ArrivalLine = uncapped.Stats.InView - 80 };
        CompileResult result = ContextCompiler.Compile(branch, ledger, fit);

        Assert.True(result.Stats.InView <= fit.ArrivalLine);
        Assert.Equal(15, result.Projection.OfType<ToolResultMessage>().Count());
        Assert.Equal(keep, result.Projection.OfType<ToolResultMessage>().Last().Equals(page.Written));
        if (keep)
        {
            Assert.All(result.Reductions, reduction =>
            {
                Assert.True(reduction.Seq < page.Seq);
                Assert.Equal(Rung.MetadataEvicted, reduction.Rung);
            });
            foreach (var reduction in result.Reductions)
            {
                ledger[reduction.Seq] = reduction.Rung;
            }

            CompileResult replay = ContextCompiler.Compile(branch, ledger, fit);
            Assert.Empty(replay.Reductions);
            Assert.Equal(result.Projection, replay.Projection);
        }
        else
        {
            Assert.Equal(page.Seq, Assert.Single(result.Reductions).Seq);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_new_artifact_page_can_replace_a_previously_sent_search_when_there_are_no_previews_left(bool leased)
    {
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Find the numbers in these files.")) };
        AddBatch(branch, "grep", 1, 4_000);
        var prior = (ResultItem)branch[^1];
        branch[^1] = prior with { Leased = leased };
        int admitted = branch.Count;
        AddBatch(branch, "artifact", 1, 3_900);
        var page = (ResultItem)branch[^1];
        branch[^1] = page with { Stored = page.Stored! with { Page = new PageRange(0, 3_900, 20_145) } };
        CompileOptions options = Branches.Options(16_384, admitted) with
        {
            Budget = Branches.Budget(16_384) with { SmallLocalWindow = true },
            Counter = OpenAiCounter.Local,
        };
        var ledger = new Dictionary<long, Rung>();
        CompileResult full = ContextCompiler.Compile(branch, ledger, options);
        CompileOptions fit = options with { ArrivalLine = full.Stats.InView - 400 };
        CompileResult result = ContextCompiler.Compile(branch, ledger, fit);
        Assert.True(result.Stats.InView <= fit.ArrivalLine);
        Assert.Equal(leased ? page.Seq : prior.Seq, Assert.Single(result.Reductions).Seq);
        Assert.Contains(leased ? prior.Written : page.Written, result.Projection);
    }

    [Fact]
    public void A_read_exposes_the_first_lines_instead_of_repeating_the_source_metadata()
    {
        const string path = "notes/one å.txt";
        const string header = $"path: {path}\nsha256: {Hash}\n";
        const string warning = "encoding: utf-16; write and edit keep it";
        string raw = $"{header}{warning}\nlines 1-45 of 56; more follow, continue with offset 46\n1 First line\n2 The release name is OPAL-6.\n{Branches.Text(2000)}";
        var file = new StubSource("art_file", "read", raw, raw.Length, Hash, $"file:{path}@sha256:{Hash}", "1-45");
        string text = StubText.For(file);
        Assert.Contains($"source: {file.FileReference} lines 1-45", text, StringComparison.Ordinal);
        Assert.Contains("preview: " + warning, text, StringComparison.Ordinal);
        Assert.Contains("offset 46", text, StringComparison.Ordinal);
        Assert.Contains("OPAL-6", text, StringComparison.Ordinal);
        Assert.Equal(text, StubText.Read(file with { Text = null }, raw));
        Assert.Contains("preview: path:", StubText.For(file with { FileReference = null }), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.For(file with { FileReference = $"file:two@sha256:{Hash}" }), StringComparison.Ordinal);
        string changed = raw.Replace(Hash, new string('f', 64), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.Read(file, changed), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.Read(file, header.TrimEnd()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_small_result_can_skip_an_expensive_preview_only_on_the_last_resort_pass()
    {
        var one = new Branches().User("Look up a file.").Round("read", 840);
        CompileOptions fit = Branches.Options(16_384) with { ArrivalLine = 1 };
        Assert.Empty(ContextCompiler.Compile(one.Items, new Dictionary<long, Rung>(), fit).Reductions);
        CompileResult compact = ContextCompiler.Compile(one.Items, new Dictionary<long, Rung>(), fit with { SetAsideAll = true });
        Assert.Equal(Rung.MetadataEvicted, Assert.Single(compact.Reductions).Rung);
        Assert.True(compact.Stats.TokensAfter < compact.Stats.TokensBefore);
        string stored = Assert.Single(one.Stored.Keys);
        Assert.Contains($"artifact: {stored}\n", Assert.Single(compact.Projection.OfType<ToolResultMessage>()).Content, StringComparison.Ordinal);

        var tiny = new Branches().User("One more.").Round("read", 5);
        Assert.Empty(ContextCompiler.Compile(tiny.Items, new Dictionary<long, Rung>(), fit with { SetAsideAll = true }).Reductions);
    }

    [Fact]
    public void A_previous_builds_recorded_marker_is_kept_byte_for_byte()
    {
        var branch = new Branches().User("Continue.").Round("read", 3500);
        var item = (ResultItem)branch.Items[^1];
        string old = $"[stored result evicted: 1 artifact, 3500 bytes. {Projector.SearchHint}]\nartifact: {item.Stored!.ArtifactId}\n";
        ToolResultMessage message = Projector.WrapResult(item, old, Branches.Boundary);
        var forms = new FormStore();
        Projected recorded = forms.Add(item.Seq, Rung.MetadataEvicted, Projected.Written(message));
        var ledger = new Dictionary<long, Rung> { [item.Seq] = Rung.MetadataEvicted };
        CompileResult result = ContextCompiler.Compile(branch.Items, ledger, Branches.Options(16_384) with { Store = forms });
        ToolResultMessage reused = Assert.Single(result.Projection.OfType<ToolResultMessage>());
        Assert.Same(recorded.Message, reused);
        Assert.Equal(ModelCodec.EncodeMessage(message), ModelCodec.EncodeMessage(reused));
    }

    [Fact]
    public void Seven_reads_and_fourteen_parallel_searches_keep_all_their_handles_in_16K()
    {
        // The live regression had a summary, a user prompt and these two protected batches.
        // Reserve room for all of that retained state before allocating space to the results.
        const int room = 16_384 - 4_096 - 512;
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Read every file and keep the total.")) };
        AddBatch(branch, "read", 7, 20_000);
        AddBatch(branch, "artifact", 14, 3_550);
        CompileOptions options = Branches.Options(16_384, fixedTokens: 9_280) with { SetAsideAll = true, ArrivalLine = room };
        CompileResult result = ContextCompiler.Compile(branch, new Dictionary<long, Rung>(), options);
        Assert.True(result.Stats.InView <= room, $"The request took {result.Stats.InView} tokens with room for {room}.");
        Assert.Equal(21, result.Projection.OfType<ToolResultMessage>().Count());
        foreach (ResultItem original in branch.OfType<ResultItem>())
        {
            ToolResultMessage projected = Assert.Single(result.Projection.OfType<ToolResultMessage>(), m => string.Equals(m.ToolCallId, original.CallId, StringComparison.Ordinal));
            Assert.Contains($"artifact: {original.Stored!.ArtifactId}\n", projected.Content, StringComparison.Ordinal);
            Assert.StartsWith("<untrusted ", projected.Content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_local_template_allowance_counts_both_halves_of_each_pair_only_once()
    {
        var branch = new Branches().User("Check.").Round("read", 20);
        ResultItem item = Assert.IsType<ResultItem>(branch.Items[^1]);
        ContextBudget standard = Branches.Budget(16_384);
        ContextBudget small = standard with { SmallLocalWindow = true };
        int plain = OpenAiCounter.Local.Tokens(item, item.Written, null, standard);
        Assert.Equal(plain + (2 * WireCounter.TemplateTokensPerMessage), OpenAiCounter.Local.Tokens(item, item.Written, null, small));
        Assert.Equal(plain, OpenAiCounter.Instance.Tokens(item, item.Written, null, small));
        Assert.Equal(0, OpenAiCounter.Local.Tokens(item, null, null, small));
    }

    [Fact]
    public void When_even_handles_exhaust_a_local_window_only_a_complete_prior_batch_can_leave()
    {
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Work through the files.")) };
        AddBatch(branch, "read", 7, 20_000);
        var steering = new UserItem(branch.Count + 1, new UserMessage("Check the bytes too.")) { IsUpdate = true };
        branch.Add(steering);
        AddBatch(branch, "artifact", 14, 3550);
        CompileOptions options = Emergency();
        CompileResult result = ContextCompiler.Compile(branch, new Dictionary<long, Rung>(), options);

        Assert.Equal(14, result.Projection.OfType<ToolResultMessage>().Count());
        Assert.Contains(branch[0].Written, result.Projection);
        Assert.Contains(steering.Written, result.Projection);
        Assert.Contains(branch[10].Written, result.Projection);
        Assert.Equal(8, result.Reductions.Count(static r => r.Rung == Rung.RoundPruned));
        Archive archive = Assert.Single(result.Markers, static item => item.Kind == MarkerKind.Catalog).Archive!;
        string contents = Encoding.UTF8.GetString(archive.Content);
        foreach (ResultItem prior in branch.Take(9).OfType<ResultItem>())
        {
            Assert.Contains(prior.CallId, contents, StringComparison.Ordinal);
        }

        Assert.All(branch.Skip(11).OfType<ResultItem>(), item => Assert.Contains(result.Projection.OfType<ToolResultMessage>(),
            shown => string.Equals(shown.ToolCallId, item.CallId, StringComparison.Ordinal) && shown.Content.Contains(item.Stored!.ArtifactId, StringComparison.Ordinal)));
        var ledger = result.Reductions.ToDictionary(static item => item.Seq, static item => item.Rung);
        CompileResult again = ContextCompiler.Compile(branch, ledger, options);
        Assert.Empty(again.Reductions);
    }

    [Fact]
    public void A_lease_or_an_append_only_request_keeps_the_earlier_batch_in_place()
    {
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Review.")) };
        AddBatch(branch, "read", 7, 8000);
        AddBatch(branch, "artifact", 3, 2000);
        CompileOptions options = Emergency();
        NoPruning(options with { Permit = Ag1.Kernel.Context.Working.RewritePermit.AppendOnly });
        NoPruning(options with { SetAsideAll = false });
        NoPruning(options with { Budget = options.Budget with { SmallLocalWindow = false } });
        branch[3] = ((ResultItem)branch[3]) with { Leased = true };
        NoPruning(options);

        void NoPruning(CompileOptions test)
        {
            CompileResult unchanged = ContextCompiler.Compile(branch, new Dictionary<long, Rung>(), test);
            Assert.Equal(10, unchanged.Projection.OfType<ToolResultMessage>().Count());
            Assert.DoesNotContain(unchanged.Reductions, static entry => entry.Rung >= Rung.RoundPruned);
        }
    }

    private static CompileOptions Emergency() => Branches.Options(16_384) with
    {
        Budget = Branches.Budget(16_384) with { SmallLocalWindow = true },
        Counter = OpenAiCounter.Local,
        SetAsideAll = true,
        ArrivalLine = 1,
    };

    private static void AddBatch(List<BranchItem> branch, string tool, int count, int bytes)
    {
        using JsonDocument arguments = JsonDocument.Parse("{}");
        ToolCallBlock[] calls = [.. Enumerable.Range(1, count).Select(index => new ToolCallBlock(tool + index, tool, arguments.RootElement.Clone()))];
        branch.Add(new AssistantItem(branch.Count + 1, new AssistantMessage(calls)));
        foreach (ToolCallBlock call in calls)
        {
            string content = Branches.Text(bytes);
            var stored = new StubSource($"art_{branch.Count:x32}", tool, content, bytes, Hash);
            branch.Add(Branches.Result(branch.Count + 1, call.Id, tool, content, stored));
        }
    }
}
