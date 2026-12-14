using Ag1.Testing.Ipc;

namespace Ag1.Fuzz.Corpus;

/// <summary>
/// The committed corpus (P5.4 contract 12, P5.5, AC-5.11; plan revision 67, design notes C3
/// and C4): at least 400 seeds per target and 2,000 in all, each at most 64 KiB, the files on disk exactly the corpus
/// <see cref="SeedCorpus"/> builds; and the corpus of each target that declares an exception meets both of its ends.
/// Set <c>AG1S_UPDATE_FIXTURES=1</c> to write the files.
/// </summary>
public sealed class CorpusTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names => [.. Targets.All.Select(static target => target.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_files_on_disk_are_exactly_the_corpus_definition(string target)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_UPDATE_FIXTURES"), "1", StringComparison.Ordinal))
        {
            SeedCorpus.WriteTo(target);
        }

        IReadOnlyList<FuzzSeed> corpus = SeedCorpus.Build(target);

        Assert.Equal(corpus.Select(static seed => seed.FileName).Order(StringComparer.Ordinal), SeedCorpus.FilesOnDisk(target), StringComparer.Ordinal);
        foreach (FuzzSeed seed in corpus)
        {
            Assert.Equal(FrameCorpus.ToHexText(seed.Bytes.Span), File.ReadAllText(Path.Combine(SeedCorpus.DirectoryOf(target), seed.FileName)));
        }
    }

    [Fact]
    public void There_are_at_least_400_seeds_per_target_and_2000_in_all_each_at_most_64_KiB()
    {
        Assert.Equal(["sse", "anthropic", "openai", "frames", "canonical-json", "mcp-wire", "paths"], Targets.All.Select(static target => target.Name), StringComparer.Ordinal);
        int all = 0;
        foreach (FuzzTarget target in Targets.All)
        {
            IReadOnlyList<FuzzSeed> corpus = SeedCorpus.Build(target.Name);
            Assert.True(corpus.Count >= SeedCorpus.MinSeedsPerTarget, $"{target.Name}: only {corpus.Count} seeds");
            Assert.All(corpus, static seed => Assert.True(seed.Bytes.Length <= SeedCorpus.MaxSeedBytes, seed.Name));
            Assert.Equal(corpus.Count, corpus.Select(static seed => seed.Name).Distinct(StringComparer.Ordinal).Count());
            all += corpus.Count;
        }

        Assert.True(all >= 2_000, $"only {all} seeds in all");
    }

    [Theory]
    [InlineData("frames")]
    [InlineData("canonical-json")]
    [InlineData("mcp-wire")]
    public async Task A_corpus_whose_target_declares_an_exception_meets_both_ends(string name)
    {
        FuzzTarget target = Targets.Named(name);
        var ends = new HashSet<SeedEnd>();
        foreach (string file in SeedCorpus.FilesOnDisk(name))
        {
            ends.Add((await SeedRun.RunAsync(target, SeedCorpus.Read(name, file), Ct)).End);
        }

        Assert.Equal([SeedEnd.Returned, SeedEnd.Declared], ends.Order());
    }
}
