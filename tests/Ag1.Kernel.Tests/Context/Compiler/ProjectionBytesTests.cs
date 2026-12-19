using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>Fast paths in a long restore must agree with a compile that starts with no cached bytes.</summary>
public sealed class ProjectionBytesTests
{
    [Fact]
    public void Restored_and_later_originals_use_the_same_rules_for_removal_and_replacement()
    {
        var store = new FormStore();
        store.Reserve(2);
        foreach (int seq in new[] { 1, 2, 3, 97 })
        {
            var item = new UserItem(seq, new UserMessage("first"));
            Projected first = store.Add(seq, Rung.Verbatim, new Projected(item.Written));
            store.Reserve(250);
            Assert.Same(first, store.Get(item, Rung.Verbatim, FormRenderer.Default, "boundary"));
            Assert.Same(first, store.Find(item.Written));
            store.Add(seq, Rung.ThinkingDropped, new Projected(new UserMessage("other")));
            store.Forget(seq);
            Assert.False(store.Has(seq, Rung.ThinkingDropped));
            Assert.True(store.Has(seq, Rung.Verbatim));
            store.Remove(seq);
            Assert.False(store.Has(seq, Rung.Verbatim));
            Assert.Null(store.Find(item.Written));
            var next = new UserItem(seq, new UserMessage("second"));
            Assert.Equal(next.Written, store.Get(next, Rung.Verbatim, FormRenderer.Default, "boundary").Message);
        }
    }

    [Fact]
    public void Plain_reductions_send_the_same_text_and_store_the_same_bytes_as_a_restart()
    {
        foreach (string text in new[] { string.Empty, "\nÅ 中 <data> & \"", "😀\t", "lone\ud800", "\udc00end" })
        {
            SameAsRestart(new ToolResultMessage("id", text, true));
            SameAsRestart(new ToolResultMessage(text, "ok", false));
            SameAsRestart(new AssistantMessage([new TextBlock(text)]));
        }

        // A projected answer must not depend on what the renderer does to its list later.
        var blocks = new List<AssistantBlock> { new TextBlock("kept") };
        var original = new AssistantMessage(blocks);
        byte[] bytes = ModelCodec.EncodeMessage(original);
        Projected form = Projected.Reduced(original);
        blocks.Clear();
        Assert.Equal(bytes, form.Bytes());
        Assert.Equal(bytes, ModelCodec.EncodeMessage(form.Message!));
        Assert.Throws<CanonicalJsonException>(() => Projected.Reduced(new ToolResultMessage("id", new string('x', CanonicalJson.MaxInputBytes), false)));
    }

    [Fact]
    public void Only_the_restored_object_can_reuse_a_line_and_the_archive_id_does_not_change()
    {
        var cache = new RestoredLines();
        var item = new UserMessage("move me\nand me 😀");
        byte[] original = ModelCodec.EncodeMessage(item);
        cache.Remember(item, original);
        Assert.Null(cache.Find(item with { }));
        ArchiveLine line = Archive.Line(73, item, cache);
        Assert.Same(original, line.Bytes);
        Archive plain = Archive.Of("boundary", Archive.Custody, 73, [Archive.Line(73, item)]);
        Archive cached = Archive.Of("boundary", Archive.Custody, 73, [line]);
        Assert.Equal(plain.Content, cached.Content);
        Assert.Equal(plain.ArtifactId, cached.ArtifactId);

        var multiline = item with { };
        cache.Remember(multiline, [.. original, (byte)'\n']);
        Assert.Null(cache.Find(multiline));
        Assert.Equal(original, Archive.Line(73, multiline, cache).Bytes);
    }

    [Fact]
    public void A_large_restore_stops_retaining_bytes_and_still_produces_its_last_line()
    {
        var cache = new RestoredLines();
        var sample = new UserMessage(new string('x', CanonicalJson.MaxInputBytes / 2));
        byte[] bytes = ModelCodec.EncodeMessage(sample);
        for (int i = 0; i < 32; i++)
        {
            cache.Remember(sample with { }, bytes);
        }

        cache.Remember(sample, bytes);
        Assert.Null(cache.Find(sample));
        Assert.Equal(bytes, Archive.Line(33, sample, cache).Bytes);
    }

    [Fact]
    public void The_bounded_preview_matches_the_full_split_for_mixed_whitespace_and_unicode()
    {
        string[] parts = ["a", "\n\t", "  ", "ø中", "\r", "\u00a0", "😀", "b", "\u2028", "…"];
        var source = new SeededRandomSource(5);
        for (int size = 0; size < 1_000; size++)
        {
            var input = new StringBuilder();
            for (int part = 0; part < size; part++)
            {
                input.Append(parts[source.NextInt(parts.Length)]);
            }

            string text = input.ToString();
            string flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (flat.Length > 360)
            {
                int left = char.IsHighSurrogate(flat[179]) ? 179 : 180;
                int right = char.IsLowSurrogate(flat[^180]) ? 179 : 180;
                flat = string.Concat(flat.AsSpan(0, left), " ... ", flat.AsSpan(flat.Length - right));
            }

            Assert.Equal(flat, StubText.Preview(text));
        }
    }

    [Fact]
    public void The_quoted_length_always_includes_the_real_boundary_escaping_and_byte_count()
    {
        foreach (OperationId? op in new OperationId?[] { null, new(1), new(UInt128.MaxValue) })
        {
            foreach (string body in new[] { "", "\r\n", "0123456789", "Å", "😀\n", "\ud800", "secret\nsecret", new string('x', 100_000) })
            {
                const string Source = "stub:read";
                const string Boundary = "secret";
                string wrapped = Envelope.Wrap(Source, op, body, Boundary);
                Assert.Equal(wrapped.Length, Envelope.Units(Source.Length, op, body, Boundary));
            }
        }
    }

    [Fact]
    public void Deferred_and_fully_rendered_reductions_agree_under_pressure()
    {
        for (int seed = 1; seed <= 70; seed++)
        {
            Branches branch = Branches.Generate(seed, turns: 7);
            CompileOptions options = Branches.Options(seed % 2 == 0 ? 8_000 : 20_000, branch.Items.Count, canonical: seed % 3 == 0);
            var ledger = new Dictionary<long, Rung>();
            CompileResult actual = ContextCompiler.Compile(branch.Items, ledger, options with { Store = new FormStore() });
            // The neutral wire never charges extra for digits. Requesting the digit scan forces the full
            // envelope to be rendered for every decision while preserving the identical token policy.
            CompileResult full = ContextCompiler.Compile(branch.Items, ledger, options with
            {
                Store = new FormStore(),
                Budget = options.Budget with { ReserveDenseDigits = true },
            });

            Assert.Equal(full.Projection.Select(ModelCodec.MessageDigest), actual.Projection.Select(ModelCodec.MessageDigest));
            Assert.Equal(full.Reductions, actual.Reductions);
            Assert.Equal(full.Markers.Select(m => m.Archive?.Digest), actual.Markers.Select(m => m.Archive?.Digest));
            Assert.Equal(full.Stats.TokensAfter, actual.Stats.TokensAfter);
            Assert.Equal(full.Stats.ResidentStubTokens, actual.Stats.ResidentStubTokens);
        }
    }

    private static void SameAsRestart(ModelMessage message)
    {
        byte[] bytes = ModelCodec.EncodeMessage(message);
        Projected form = Projected.Reduced(message);
        Assert.Equal((Sha256Digest.Compute(bytes), bytes.Length), form.Encoded);
        Assert.Equal(bytes, form.Bytes());
        Assert.Equal(bytes, ModelCodec.EncodeMessage(form.Message!));
        Assert.Equal(Projected.UnitsOf(ModelCodec.DecodeMessage(bytes)), form.Units);
        form.MarkStored();
        Assert.True(form.IsStored);
        Assert.Equal(bytes, form.Bytes());
    }
}
