using System.Text;

namespace Ag1.Kernel.Skills;

/// <summary>
/// Which installed skill an owner's request is for (skills of 2026-12-10): a deterministic score, no model and no randomness, so a turn's
/// suggestion is the same at every replay and the corpus's precision and recall are what a run will see. The request and each skill's
/// name and listing are cut into words, lower-cased, common words left out, and endings taken off; a word the request shares with a skill
/// scores by how few of the shelf's skills have it (counted among at least <see cref="SkillMatchThresholds.MinShelf"/>), a word of the
/// skill's name twice. A skill is suggested when it scores at least
/// <see cref="SkillMatchThresholds.MinScore"/> on at least <see cref="SkillMatchThresholds.MinWords"/> shared words; at most one, or two
/// when the second scores within <see cref="SkillMatchThresholds.NearTie"/> of the first.
/// </summary>
public static class SkillMatcher
{
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "that", "this", "from", "into", "onto", "your", "you", "our", "are", "was", "were", "has", "have", "had",
        "will", "would", "should", "could", "can", "may", "might", "must", "not", "but", "all", "any", "each", "some", "what", "when", "where",
        "which", "who", "why", "how", "use", "used", "using", "user", "users", "ask", "asks", "asked", "want", "wants", "need", "needs", "please",
        "make", "makes", "made", "get", "gets", "let", "lets", "one", "two", "its", "it's", "them", "they", "their", "there", "then", "than",
        "about", "after", "before", "over", "under", "also", "just", "only", "like", "more", "most", "other", "such", "these", "those", "very",
        "here", "now", "out", "off", "via", "per", "skill", "skills", "help", "helps", "something", "thing", "things", "look", "take", "give",
        "write", "writes", "new", "file", "files", "code", "change", "changes", "work", "works", "check", "checks", "do", "does", "did",
    };

    /// <summary>The skills of <paramref name="shelf"/> the model is shown that <paramref name="request"/> is for, best first; at most two.</summary>
    public static IReadOnlyList<string> Suggest(SkillShelf? shelf, string request, IReadOnlyCollection<string>? leaveOut = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        SkillListing[] listed = shelf is null ? [] : [.. shelf.Listed];
        if (listed.Length == 0)
        {
            return [];
        }

        IReadOnlySet<string> asked = Words(request);
        var named = listed.Select(static skill => Words(skill.Name.Replace('-', ' '))).ToArray();
        var described = listed.Select(static skill => Words(skill.Listing)).ToArray();
        var scores = new List<(string Name, double Score)>();
        for (int at = 0; at < listed.Length; at++)
        {
            if (leaveOut?.Contains(listed[at].Name, StringComparer.Ordinal) == true)
            {
                continue;
            }

            double score = 0;
            int shared = 0;
            foreach (string word in asked)
            {
                bool inName = named[at].Contains(word);
                if (!inName && !described[at].Contains(word))
                {
                    continue;
                }

                int having = Enumerable.Range(0, listed.Length).Count(other => named[other].Contains(word) || described[other].Contains(word));
                score += Math.Log(1.0 + ((double)Math.Max(listed.Length, SkillMatchThresholds.MinShelf) / having)) * (inName ? 2.0 : 1.0);
                shared++;
            }

            if (shared >= SkillMatchThresholds.MinWords && score >= SkillMatchThresholds.MinScore)
            {
                scores.Add((listed[at].Name, score));
            }
        }

        var best = scores.OrderByDescending(static one => one.Score).ThenBy(static one => one.Name, StringComparer.Ordinal).ToList();
        return best.Count switch
        {
            0 => [],
            1 => [best[0].Name],
            _ => best[1].Score >= best[0].Score * SkillMatchThresholds.NearTie ? [best[0].Name, best[1].Name] : [best[0].Name],
        };
    }

    /// <summary>The words of <paramref name="text"/> as the matcher compares them.</summary>
    public static IReadOnlySet<string> Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = new HashSet<string>(StringComparer.Ordinal);
        var word = new StringBuilder();
        foreach (char one in text + " ")
        {
            if (char.IsLetterOrDigit(one))
            {
                word.Append(char.ToLowerInvariant(one));
                continue;
            }

            if (word.Length >= 3 && !Common.Contains(word.ToString()))
            {
                string stem = Stem(word.ToString());
                if (!Common.Contains(stem))
                {
                    words.Add(stem);
                }
            }

            word.Clear();
        }

        return words;
    }

    /// <summary>A word without the endings that change least what it means: <c>-ing</c>, <c>-ed</c>, <c>-es</c>, <c>-s</c>.</summary>
    private static string Stem(string word)
    {
        foreach (string ending in (ReadOnlySpan<string>)["ing", "ed", "es", "s"])
        {
            if (word.Length - ending.Length >= 4 && word.EndsWith(ending, StringComparison.Ordinal) && !word.EndsWith("ss", StringComparison.Ordinal))
            {
                return word[..^ending.Length];
            }
        }

        return word;
    }
}
