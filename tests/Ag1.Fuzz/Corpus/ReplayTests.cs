namespace Ag1.Fuzz.Corpus;

/// <summary>
/// AC-5.11: the committed corpus replayed as tests (P5.4 contract 12; plan revision 67,
/// design notes C4). Every seed of every target ends within 1 s, with a result whose
/// properties hold or with the one exception its target declares.
/// </summary>
public sealed class ReplayTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Seeds
    {
        get
        {
            var seeds = new TheoryData<string, string>();
            foreach (FuzzTarget target in Targets.All)
            {
                foreach (string file in SeedCorpus.FilesOnDisk(target.Name))
                {
                    seeds.Add(target.Name, file);
                }
            }

            return seeds;
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Each_seed_ends_within_a_second_with_a_result_or_its_target_s_declared_exception(string target, string file)
    {
        (SeedEnd end, Exception? error) = await SeedRun.RunAsync(Targets.Named(target), SeedCorpus.Read(target, file), Ct);

        Assert.True(end is SeedEnd.Returned or SeedEnd.Declared, $"{target}/{file}: {end} {error}");
    }
}
