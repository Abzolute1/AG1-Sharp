using Ag1.Domain.Ports;

namespace Ag1.Kernel.Episodes;

/// <summary>
/// The closed episodes of a workspace for a query, best first (plan revision 38, R3 and R6): the prefilter, the match,
/// then the health of the best 10, whose files are checked; ties go to the episode closed later.
/// </summary>
internal static class EpisodeRanking
{
    /// <summary>How many of the best matches have their files checked.</summary>
    public const int Checked = 10;

    /// <summary>The episodes that pass the prefilter and match at all, best match first, at most <see cref="Checked"/>.</summary>
    public static IReadOnlyList<(EpisodeText Text, int Matched)> Best(string query, IReadOnlyList<ClosedEpisode> corpus)
    {
        IReadOnlyList<string> terms = EpisodeScore.Terms(query);
        return [.. corpus
            .Select(EpisodeText.From)
            .Where(text => EpisodeScore.Candidate(terms, text))
            .Select(text => (Text: text, Matched: EpisodeScore.Matched(terms, text)))
            .Where(static pair => pair.Matched > 0)
            .OrderByDescending(static pair => pair.Matched)
            .ThenByDescending(static pair => pair.Text.Episode.ClosedSeq)
            .Take(Checked)];
    }

    /// <summary>The files the best matches cite, each path once: what their health is checked over.</summary>
    public static IReadOnlyList<(string Path, string Sha256)> Files(IReadOnlyList<(EpisodeText Text, int Matched)> best) =>
        [.. best.SelectMany(static pair => pair.Text.Files).DistinctBy(static file => file.Path, StringComparer.Ordinal).Take(Execution.KernelTools.MaxDigestPaths)];

    /// <summary>The best matches with their health, best first, at most <paramref name="limit"/>.</summary>
    public static IReadOnlyList<(EpisodeText Text, int Score)> Rank(IReadOnlyList<(EpisodeText Text, int Matched)> best, IReadOnlyDictionary<string, string?>? found, int limit) =>
        [.. best
            .Select(pair => (pair.Text, Score: pair.Matched + EpisodeScore.HealthOf(pair.Text, found)))
            .OrderByDescending(static pair => pair.Score)
            .ThenByDescending(static pair => pair.Text.Episode.ClosedSeq)
            .Take(limit)];
}
