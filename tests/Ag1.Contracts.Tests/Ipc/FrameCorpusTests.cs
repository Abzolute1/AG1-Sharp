using Ag1.Contracts.Ipc;
using Ag1.Testing;
using Ag1.Testing.Ipc;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// The frame corpus (AC-1.19): every fixture file decodes to a frame or throws <see cref="FrameProtocolException"/>
/// and nothing else. Set <c>AG1S_UPDATE_FIXTURES=1</c> to rewrite the files from <see cref="FrameCorpus"/>.
/// </summary>
public sealed class FrameCorpusTests
{
    private static readonly string CorpusDirectory = RepositoryPaths.Fixture("ipc", "frames");

    public static TheoryData<string> Files => [.. FilesOnDisk()];

    [Fact]
    public void The_fixture_files_are_exactly_the_corpus_definition()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_UPDATE_FIXTURES"), "1", StringComparison.Ordinal))
        {
            FrameCorpus.WriteTo(CorpusDirectory);
        }

        IReadOnlyList<FrameCorpusEntry> corpus = FrameCorpus.Build();

        Assert.Equal(corpus.Select(static e => e.FileName).Order(StringComparer.Ordinal), FilesOnDisk(), StringComparer.Ordinal);
        foreach (FrameCorpusEntry entry in corpus)
        {
            Assert.Equal(FrameCorpus.ToHexText(entry.Bytes.Span), File.ReadAllText(Path.Combine(CorpusDirectory, entry.FileName)));
        }
    }

    [Fact]
    public void The_corpus_has_at_least_two_hundred_seeds_of_every_required_family()
    {
        IReadOnlyList<FrameCorpusEntry> corpus = FrameCorpus.Build();

        Assert.True(corpus.Count >= 200, $"only {corpus.Count} seeds");
        Assert.True(corpus.Count(static e => e.Valid) >= 40);
        foreach (string family in new[] { "truncated-", "magic-", "version-", "flags-", "reserved-", "length-", "json-", "duplicate-" })
        {
            Assert.Contains(corpus, e => !e.Valid && e.Name.StartsWith(family, StringComparison.Ordinal));
        }

        for (int offset = 0; offset < FrameCodec.HeaderLength; offset++)
        {
            Assert.Contains(corpus, e => !e.Valid && e.Bytes.Length == offset);
        }

        Assert.Equal(corpus.Count, corpus.Select(static e => e.FileName).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Fixture_decodes_to_a_frame_or_throws_a_frame_protocol_exception(string file)
    {
        byte[] bytes = FrameCorpus.FromHexText(File.ReadAllText(Path.Combine(CorpusDirectory, file)));

        if (file.StartsWith("valid-", StringComparison.Ordinal))
        {
            Envelope envelope = EnvelopeCodec.DecodeFrame(bytes);
            Envelope again = EnvelopeCodec.DecodeFrame(EnvelopeCodec.EncodeFrame(envelope));

            Assert.Equal(envelope.Id, again.Id);
            Assert.Equal(envelope.Kind, again.Kind);
            Assert.Equal(envelope.Method, again.Method);
        }
        else
        {
            Assert.StartsWith("bad-", file, StringComparison.Ordinal);
            Assert.Throws<FrameProtocolException>(() => EnvelopeCodec.DecodeFrame(bytes));
        }
    }

    [Fact]
    public void Hello_fixtures_carry_well_formed_handshake_bodies()
    {
        int checkedBodies = 0;
        foreach (FrameCorpusEntry entry in FrameCorpus.Build().Where(static e => e.Valid))
        {
            Envelope envelope = EnvelopeCodec.DecodeFrame(entry.Bytes.Span);
            if (envelope.Kind == EnvelopeKind.Hello)
            {
                Assert.Equal(IpcProtocol.Name, Handshake.ReadHello(envelope).Protocol);
                checkedBodies++;
            }
            else if (envelope.Kind == EnvelopeKind.HelloAck)
            {
                Assert.Equal(1, Handshake.ReadHelloAck(envelope).Version);
                checkedBodies++;
            }
        }

        Assert.True(checkedBodies >= 9);
    }

    private static string[] FilesOnDisk() =>
        Directory.Exists(CorpusDirectory)
            ? [.. Directory.GetFiles(CorpusDirectory, "*.hex").Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal)]
            : [];
}
