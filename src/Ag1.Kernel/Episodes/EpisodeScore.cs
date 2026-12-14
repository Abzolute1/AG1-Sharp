using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Episodes;

/// <summary>
/// The score of a closed episode for a query (P4.4 contract 5; plan revision 38, readings R5 and R6). Terms are runs of
/// letters or digits of at least two characters, in lower case. A trigram prefilter keeps only episodes that share a
/// character trigram of a query term; the query's phrase adds 40, 30 and 12 in the title, a claim and the body; each
/// query term adds 7, 5 and 2; the health of the files its claims cite adds or takes 3. A pure function: the same
/// query and episodes always give the same scores.
/// </summary>
internal static class EpisodeScore
{
    public const int TitlePhrase = 40, ClaimPhrase = 30, BodyPhrase = 12;
    public const int TitleTerm = 7, ClaimTerm = 5, BodyTerm = 2;
    public const int Health = 3;

    /// <summary>The terms of <paramref name="text"/>, in order, repeats kept.</summary>
    public static IReadOnlyList<string> Terms(string text)
    {
        var terms = new List<string>();
        var term = new StringBuilder();
        foreach (char one in text.ToLower(CultureInfo.InvariantCulture))
        {
            if (char.IsLetterOrDigit(one))
            {
                term.Append(one);
                continue;
            }

            Flush(terms, term);
        }

        Flush(terms, term);
        return terms;
    }

    /// <summary>Whether the episode passes the trigram prefilter for <paramref name="query"/>'s terms.</summary>
    public static bool Candidate(IReadOnlyList<string> query, EpisodeText episode)
    {
        HashSet<string> wanted = Trigrams(query);
        if (wanted.Count == 0)
        {
            return true;
        }

        HashSet<string> held = Trigrams([.. Terms(episode.Episode.Title), .. episode.Claims.SelectMany(Terms), .. Terms(episode.Body)]);
        return wanted.Overlaps(held);
    }

    /// <summary>The score without health: phrase and terms.</summary>
    public static int Matched(IReadOnlyList<string> query, EpisodeText episode)
    {
        IReadOnlyList<string> title = Terms(episode.Episode.Title);
        IReadOnlyList<string>[] claims = [.. episode.Claims.Select(Terms)];
        IReadOnlyList<string> body = Terms(episode.Body);
        int score = 0;
        if (query.Count >= 2)
        {
            string phrase = string.Join(' ', query);
            score += (Holds(title, phrase) ? TitlePhrase : 0) + (claims.Any(claim => Holds(claim, phrase)) ? ClaimPhrase : 0) + (Holds(body, phrase) ? BodyPhrase : 0);
        }

        foreach (string term in query.Distinct(StringComparer.Ordinal))
        {
            score += (title.Contains(term, StringComparer.Ordinal) ? TitleTerm : 0)
                + (claims.Any(claim => claim.Contains(term, StringComparer.Ordinal)) ? ClaimTerm : 0)
                + (body.Contains(term, StringComparer.Ordinal) ? BodyTerm : 0);
        }

        return score;
    }

    /// <summary>
    /// The health of the files the episode cites: +3 when every one hashes as cited, -3 when one is stale or missing,
    /// 0 when it cites none or not every one was checked.
    /// </summary>
    public static int HealthOf(EpisodeText episode, IReadOnlyDictionary<string, string?>? found)
    {
        if (episode.Files.Count == 0 || found is null || !episode.Files.All(file => found.ContainsKey(file.Path)))
        {
            return 0;
        }

        return episode.Files.All(file => string.Equals(found[file.Path], file.Sha256, StringComparison.Ordinal)) ? Health : -Health;
    }

    private static void Flush(List<string> terms, StringBuilder term)
    {
        if (term.Length >= 2)
        {
            terms.Add(term.ToString());
        }

        term.Clear();
    }

    /// <summary>Whether the field's terms, joined by one space, hold the phrase as whole terms.</summary>
    private static bool Holds(IReadOnlyList<string> field, string phrase) =>
        (" " + string.Join(' ', field) + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);

    private static HashSet<string> Trigrams(IEnumerable<string> terms)
    {
        var trigrams = new HashSet<string>(StringComparer.Ordinal);
        foreach (string term in terms.Where(static term => term.Length >= 3))
        {
            for (int at = 0; at + 3 <= term.Length; at++)
            {
                trigrams.Add(term.Substring(at, 3));
            }
        }

        return trigrams;
    }
}
