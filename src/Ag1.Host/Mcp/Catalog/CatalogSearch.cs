using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Mcp;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The catalog's filter (the owner's request of 2026-12-03), over a <see cref="CatalogIndex"/>: every word typed must be found in a
/// server's name, registry name, publisher or description, and the servers are ranked by where each word was found, a whole name first
/// and a word in a description last, a curated server a little above another; with nothing typed, the curated list first in its rank,
/// then servers whose publisher the registry checked by its domain, then servers with a website or repository, then the rest, each part
/// most recently updated first, and last the servers of a bulk publisher. A category narrows the list ("recently added" orders it newest
/// first); a page is 30 servers unless asked otherwise.
/// </summary>
internal static class CatalogSearch
{
    /// <summary>A page's size when none is asked for.</summary>
    public const int DefaultLimit = 30;

    /// <summary>How recent a server is to be "recently added".</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromDays(30);

    private const int MaxWords = 8;
    private const int CuratedBonus = 30;

    /// <summary>The rows of the page <paramref name="request"/> asks for, how many match, the next page's cursor and the categories.</summary>
    /// <exception cref="McpException">The category or cursor is not one this list gives.</exception>
    public static CatalogSelection Select(CatalogIndex index, McpCatalogListBody request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(request);
        string category = request.Category ?? McpCatalogCategories.All;
        if (!McpCatalogCategories.Every.Contains(category, StringComparer.Ordinal))
        {
            throw Invalid("A category is one of " + string.Join(", ", McpCatalogCategories.Every) + ".");
        }

        int limit = Math.Clamp(request.Limit ?? DefaultLimit, 1, 100);
        int start = 0;
        if (request.Cursor is { } cursor && (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out start) || start < 0))
        {
            throw Invalid("The cursor is not one this list gave.");
        }

        long recent = (now - Recent).UtcTicks;
        List<int> matched = Match(index, Words(request.Query), category, recent);
        int[] page = [.. matched.Skip(start).Take(limit)];
        string? next = start + limit < matched.Count ? (start + limit).ToString(CultureInfo.InvariantCulture) : null;
        return new CatalogSelection(page, matched.Count, next, Categories(index, recent));
    }

    /// <summary>A page of <paramref name="entries"/> held whole (the shipped list, or a test's), each marked by <paramref name="mark"/>.</summary>
    /// <exception cref="McpException">The category or cursor is not one this list gives.</exception>
    public static McpCatalogPageBody Page(IReadOnlyList<CatalogEntry> entries, McpCatalogListBody request, McpCatalogSourceBody source, Func<CatalogEntry, McpCatalogEntryBody> mark, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mark);
        CatalogIndex index = CatalogIndexBuilder.FromEntries(entries, []);
        CatalogSelection selection = Select(index, request, now);
        return new McpCatalogPageBody([.. selection.Rows.Select(row => mark(index.Held(row)!))], [], selection.Total, source, selection.Categories, selection.NextCursor);
    }

    /// <summary>The entries that hold every word, best first; all of them in the directory's order when there are no words.</summary>
    public static IEnumerable<CatalogEntry> Rank(IEnumerable<CatalogEntry> entries, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        CatalogIndex index = CatalogIndexBuilder.FromEntries(entries, []);
        return Match(index, [.. words], McpCatalogCategories.All, 0).Select(row => index.Held(row)!);
    }

    /// <summary>The words of a query, in lower case; at most eight.</summary>
    public static string[] Words(string? query) =>
        query is null ? [] : [.. query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length <= 64).Distinct(StringComparer.Ordinal).Take(MaxWords)];

    /// <summary>The rows in <paramref name="category"/> that hold every word, best first.</summary>
    private static List<int> Match(CatalogIndex index, string[] words, string category, long recent)
    {
        if (words.Length == 0)
        {
            List<int> within = [.. index.Order.Where(row => In(index, row, category, recent))];
            if (string.Equals(category, McpCatalogCategories.New, StringComparison.Ordinal))
            {
                within.Sort((left, right) =>
                {
                    int compared = index.Row(right).Published.CompareTo(index.Row(left).Published);
                    return compared != 0 ? compared : index.LowName(left).SequenceCompareTo(index.LowName(right));
                });
            }

            return within;
        }

        byte[][] wanted = [.. words.Select(static word => Encoding.UTF8.GetBytes(word))];
        var scored = new List<(int Row, int Score)>();
        for (int row = 0; row < index.Count; row++)
        {
            if (In(index, row, category, recent) && Score(index, row, wanted) is > 0 and int score)
            {
                scored.Add((row, score));
            }
        }

        scored.Sort((left, right) => index.Compare(left.Row, left.Score, right.Row, right.Score));
        return [.. scored.Select(static item => item.Row)];
    }

    /// <summary>How well row <paramref name="row"/> matches: 0 when a word is found nowhere.</summary>
    private static int Score(CatalogIndex index, int row, byte[][] words)
    {
        ReadOnlySpan<byte> name = index.LowName(row);
        int total = 0;
        foreach (byte[] word in words)
        {
            int best = name.SequenceEqual(word) ? 100
                : name.StartsWith(word) ? 60
                : StartsAWord(name, word) ? 45
                : name.IndexOf(word) >= 0 ? 35
                : index.LowId(row).IndexOf(word) >= 0 ? 25
                : index.LowPublisher(row).IndexOf(word) >= 0 ? 20
                : StartsAWord(index.LowDescription(row), word) ? 12
                : index.LowDescription(row).IndexOf(word) >= 0 ? 8
                : 0;
            if (best == 0)
            {
                return 0;
            }

            total += best;
        }

        return total + (index.Row(row).Featured ? CuratedBonus : 0);
    }

    /// <summary>Whether <paramref name="word"/> starts a word of <paramref name="text"/>: found after a character that is not a letter or digit.</summary>
    private static bool StartsAWord(ReadOnlySpan<byte> text, ReadOnlySpan<byte> word)
    {
        int from = 0;
        while (from < text.Length && text[from..].IndexOf(word) is int found and >= 0)
        {
            int at = from + found;
            if (at == 0 || (text[at - 1] < 0x80 && !char.IsAsciiLetterOrDigit((char)text[at - 1])))
            {
                return true;
            }

            from = at + 1;
        }

        return false;
    }

    private static bool In(CatalogIndex index, int at, string category, long recent)
    {
        ref readonly CatalogRow row = ref index.Row(at);
        return category switch
        {
            McpCatalogCategories.Featured => row.Featured,
            McpCatalogCategories.Remote => row.Has(CatalogRowFlags.Remote),
            McpCatalogCategories.Local => row.Has(CatalogRowFlags.Local),
            McpCatalogCategories.NoCredentials => !row.Has(CatalogRowFlags.CredentialsRequired),
            McpCatalogCategories.New => row.Published != 0 && row.Published >= recent,
            _ => true,
        };
    }

    private static IReadOnlyList<McpCatalogCategoryBody> Categories(CatalogIndex index, long recent)
    {
        int fresh = 0;
        for (int row = 0; row < index.Count; row++)
        {
            fresh += In(index, row, McpCatalogCategories.New, recent) ? 1 : 0;
        }

        return
        [
            new(McpCatalogCategories.All, "All servers", index.Count),
            new(McpCatalogCategories.Featured, "Featured", index.FeaturedCount),
            new(McpCatalogCategories.Local, "Runs on this PC", index.LocalCount),
            new(McpCatalogCategories.Remote, "Remote", index.RemoteCount),
            new(McpCatalogCategories.NoCredentials, "Needs no key", index.FreeCount),
            new(McpCatalogCategories.New, "Recently added", fresh),
        ];
    }

    private static McpException Invalid(string why) => new(ErrorCodes.McpRegistrationInvalid, why);
}
