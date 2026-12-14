using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Episodes;

namespace Ag1.Kernel.Tests.Episodes;

/// <summary>
/// Episode retrieval's scores (design spec P4.4 contract 5, AC-4.05; plan revision 38, R5 and R6), each worked out
/// by hand in the comment beside it: terms are lower-case runs of letters or digits of two or more; the phrase adds
/// 40, 30 and 12 in the title, a claim and the body; each term 7, 5 and 2; file health 3.
/// </summary>
public sealed class EpisodeScoreTests
{
    private const string Sha = "0000000000000000000000000000000000000000000000000000000000000001";

    // Title "Fix the flaky cache test"; claim "The cache test fails under load." citing src/cache.cs; outcome failed.
    private static readonly ClosedEpisode Flaky = Episode(1, "Fix the flaky cache test", "failed", ("The cache test fails under load.", $"file:src/cache.cs@sha256:{Sha}"));

    // Title "Speed up the build"; claim "The cache makes the build faster."; no files.
    private static readonly ClosedEpisode Build = Episode(2, "Speed up the build", "completed", ("The cache makes the build faster.", null));

    // Title "Rename the logger"; claim "Logging uses Serilog."; nothing shares a trigram with the queries below.
    private static readonly ClosedEpisode Logger = Episode(3, "Rename the logger", "abandoned", ("Logging uses Serilog.", null));

    [Fact]
    public void A_term_is_a_lower_case_run_of_two_or_more_letters_or_digits()
    {
        Assert.Equal(["hello", "wörld", "b2", "src", "cache", "cs"], EpisodeScore.Terms("Hello, Wörld! a b2 x src/cache.cs"));
    }

    [Fact]
    public void The_scores_of_a_three_term_query_are_those_worked_out_by_hand()
    {
        IReadOnlyList<string> query = EpisodeScore.Terms("flaky cache test");

        // Flaky: phrase in the title 40; flaky 7 (title); cache 7 + 5 + 2 (title, claim, body: src/cache.cs); test 7 + 5 (title, claim) = 73.
        Assert.Equal(73, EpisodeScore.Matched(query, EpisodeText.From(Flaky)));

        // Build: only cache, in a claim, 5.
        Assert.Equal(5, EpisodeScore.Matched(query, EpisodeText.From(Build)));

        // Logger shares no trigram with flaky, cache or test, and is not a candidate.
        Assert.False(EpisodeScore.Candidate(query, EpisodeText.From(Logger)));
        Assert.True(EpisodeScore.Candidate(query, EpisodeText.From(Build)));
    }

    [Fact]
    public void A_one_term_query_has_no_phrase_and_a_query_of_short_terms_prefilters_nothing()
    {
        // cache: 7 + 5 + 2 for Flaky, 5 for Build; no phrase for one term.
        Assert.Equal(14, EpisodeScore.Matched(EpisodeScore.Terms("cache"), EpisodeText.From(Flaky)));
        Assert.Equal(5, EpisodeScore.Matched(EpisodeScore.Terms("cache"), EpisodeText.From(Build)));

        // "up" has no trigram: every episode passes the prefilter; Build's title holds "up": 7.
        Assert.True(EpisodeScore.Candidate(EpisodeScore.Terms("up"), EpisodeText.From(Logger)));
        Assert.Equal(7, EpisodeScore.Matched(EpisodeScore.Terms("up"), EpisodeText.From(Build)));

        // A phrase is matched as whole terms: "he flaky" is not in "the flaky".
        Assert.Equal(7, EpisodeScore.Matched(EpisodeScore.Terms("he flaky"), EpisodeText.From(Flaky)));
    }

    [Fact]
    public void The_phrase_counts_in_a_claim_and_in_the_body_and_a_repeated_term_counts_once()
    {
        // "cache test": phrase in the title 40 and in the claim 30; cache 7 + 5 + 2; test 7 + 5 = 96.
        Assert.Equal(96, EpisodeScore.Matched(EpisodeScore.Terms("cache test"), EpisodeText.From(Flaky)));

        // "src cache": only the body holds the phrase (its source src/cache.cs), 12; src 2; cache 7 + 5 + 2 = 28.
        Assert.Equal(28, EpisodeScore.Matched(EpisodeScore.Terms("src cache"), EpisodeText.From(Flaky)));

        // "cache cache": the phrase is nowhere; cache counts once, 5.
        Assert.Equal(5, EpisodeScore.Matched(EpisodeScore.Terms("cache cache"), EpisodeText.From(Build)));
    }

    [Fact]
    public void A_candidate_that_matches_nothing_is_no_result_and_the_ten_latest_of_equal_matches_are_checked()
    {
        // "cachet" shares cac, ach and che with cache, so Flaky passes the prefilter, but no term matches.
        Assert.True(EpisodeScore.Candidate(EpisodeScore.Terms("cachet"), EpisodeText.From(Flaky)));
        Assert.Empty(EpisodeRanking.Best("cachet", [Flaky, Build, Logger]));

        // Twelve equal matches: the ten closed latest are kept for the health check.
        ClosedEpisode[] twelve = [.. Enumerable.Range(1, 12).Select(static seq => Episode(seq, "Speed up the build", "partial", ("The cache makes the build faster.", null)))];
        Assert.Equal([12L, 11, 10, 9, 8, 7, 6, 5, 4, 3], EpisodeRanking.Best("cache", twelve).Select(static pair => pair.Text.Episode.ClosedSeq));
    }

    [Fact]
    public void The_tail_shows_at_most_three_pointers_that_score_twenty_in_at_most_2400_units()
    {
        EpisodeText flaky = EpisodeText.From(Flaky);
        Assert.Equal(
            [$"{Flaky.EpisodeId} [failed] Fix the flaky cache test: The cache test fails under load."],
            EpisodePointers.Lines([(flaky, 20), (EpisodeText.From(Build), 19)]));
        Assert.Equal(3, EpisodePointers.Lines([(flaky, 50), (flaky, 40), (flaky, 30), (flaky, 25)]).Count);

        // A line that does not fit is cut to what is left, and nothing follows it.
        EpisodeText longer = EpisodeText.From(Episode(9, new string('t', 200), "partial", (new string('c', 2_300), null)));
        IReadOnlyList<string> cut = EpisodePointers.Lines([(flaky, 90), (longer, 80), (flaky, 70)]);
        Assert.Equal(2, cut.Count);
        Assert.Equal(2_400, string.Join('\n', cut).Length);
    }

    [Fact]
    public void Health_adds_three_when_every_cited_file_is_current_and_takes_three_when_one_is_not()
    {
        EpisodeText flaky = EpisodeText.From(Flaky);
        Assert.Equal(3, EpisodeScore.HealthOf(flaky, Found(("src/cache.cs", Sha))));
        Assert.Equal(-3, EpisodeScore.HealthOf(flaky, Found(("src/cache.cs", "f" + Sha[1..]))));
        Assert.Equal(-3, EpisodeScore.HealthOf(flaky, Found(("src/cache.cs", null))));

        // Not checked, or not every file checked, or no file cited: nothing.
        Assert.Equal(0, EpisodeScore.HealthOf(flaky, null));
        Assert.Equal(0, EpisodeScore.HealthOf(flaky, Found(("other.cs", Sha))));
        Assert.Equal(0, EpisodeScore.HealthOf(EpisodeText.From(Build), Found(("src/cache.cs", Sha))));
    }

    [Fact]
    public void Ranking_puts_the_best_score_first_drops_what_matches_nothing_and_breaks_ties_by_the_later_close()
    {
        ClosedEpisode later = Episode(4, "Speed up the build", "partial", ("The cache makes the build faster.", null));
        IReadOnlyList<(EpisodeText Text, int Matched)> best = EpisodeRanking.Best("flaky cache test", [Flaky, Build, Logger, later]);

        // 73 + 3 for Flaky; 5 and 5 for the two builds, the later closed first; Logger is not there.
        IReadOnlyList<(EpisodeText Text, int Score)> ranked = EpisodeRanking.Rank(best, Found(("src/cache.cs", Sha)), 10);
        Assert.Equal([(1L, 76), (4L, 5), (2L, 5)], ranked.Select(static pair => (pair.Text.Episode.ClosedSeq, pair.Score)));
        Assert.Equal([("src/cache.cs", Sha)], EpisodeRanking.Files(best));
        Assert.Single(EpisodeRanking.Rank(best, null, 1));
        Assert.Empty(EpisodeRanking.Best("zebra", [Flaky, Build, Logger]));
    }

    private static ClosedEpisode Episode(long seq, string title, string outcome, (string Statement, string? Source) claim)
    {
        string sources = claim.Source is null ? "[]" : $"[\"{claim.Source}\"]";
        return new ClosedEpisode(new EpisodeId((UInt128)seq), title, outcome, $$"""[{"kind":"Fact","sources":{{sources}},"statement":"{{claim.Statement}}"}]""", seq);
    }

    private static Dictionary<string, string?> Found(params (string Path, string? Sha256)[] files) =>
        files.ToDictionary(static file => file.Path, static file => file.Sha256, StringComparer.Ordinal);
}
