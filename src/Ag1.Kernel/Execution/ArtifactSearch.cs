using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Context.Recorded;

namespace Ag1.Kernel.Execution;

/// <summary>
/// <c>artifact search</c> (context pass 2B; audit X2): the lines of the session's stored content that match a query, best first — the
/// whole query as written before its words apart, more of its words before fewer, a line that reports a failure before one that does not,
/// and only then the newer artifact first — each with its line number and the one call that reads it in context. Matching ignores case.
/// </summary>
internal static class ArtifactSearch
{
    /// <summary>The most matching lines weighed before the best are kept.</summary>
    public const int MostCandidates = 5_000;

    /// <summary>How many lines around a hit its read call shows on either side.</summary>
    public const int Around = 5;

    private const int HitUnits = 200;

    private static readonly string[] Failure = ["error", "fail", "exception", "fatal", "panic"];

    /// <summary>The best <paramref name="limit"/> hits of <paramref name="query"/> in <paramref name="searched"/>, newest artifact first.</summary>
    public static async Task<JsonElement> RunAsync(IBlobStore blobs, IEnumerable<ArtifactRecorded> searched, string query, int limit, CancellationToken cancellationToken)
    {
        string[] words = [.. query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
        var hits = new List<(int Score, int Age, ArtifactId Artifact, int Line, int Column, string Text)>();
        int age = 0;
        foreach (ArtifactRecorded artifact in searched)
        {
            byte[] content = await ArtifactContent.ReadAsync(blobs, artifact, cancellationToken).ConfigureAwait(false);
            string[] lines = Encoding.UTF8.GetString(content).Split('\n');
            for (int index = 0; index < lines.Length && hits.Count < MostCandidates; index++)
            {
                string line = lines[index].TrimEnd('\r');
                int phrase = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                int found = words.Count(word => line.Contains(word, StringComparison.OrdinalIgnoreCase));
                if (phrase < 0 && found == 0)
                {
                    continue;
                }

                int score = (phrase >= 0 ? 100 : 0) + (10 * found) + (Failure.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase)) ? 3 : 0);
                if (phrase < 0)
                {
                    int at = words.Select(word => line.IndexOf(word, StringComparison.OrdinalIgnoreCase)).Where(static column => column >= 0).Min();
                    hits.Add((score, age, artifact.ArtifactId, index + 1, at + 1, Cut(line, at, 1)));
                    continue;
                }

                // Every place the whole query stands is a hit, several in one line among them: a stored result is often one long line.
                for (int at = phrase; at >= 0 && hits.Count < MostCandidates; at = line.IndexOf(query, at + query.Length, StringComparison.OrdinalIgnoreCase))
                {
                    hits.Add((score, age, artifact.ArtifactId, index + 1, at + 1, Cut(line, at, query.Length)));
                }
            }

            age++;
            if (hits.Count == MostCandidates)
            {
                break;
            }
        }

        return CognitionJson.Build(writer =>
        {
            writer.WriteStartArray("hits");
            foreach ((int _, int _, ArtifactId artifact, int line, int column, string text) in hits.OrderByDescending(static hit => hit.Score).ThenBy(static hit => hit.Age).ThenBy(static hit => hit.Line).Take(limit))
            {
                writer.WriteStartObject();
                writer.WriteString("artifact", artifact.ToString());
                writer.WriteNumber("line", line);
                writer.WriteNumber("column", column);
                writer.WriteString("text", text);
                writer.WriteString("read", string.Create(CultureInfo.InvariantCulture, $"{{\"op\":\"read\",\"id\":\"{artifact}\",\"lines\":\"{Math.Max(1, line - Around)}-{line + Around}\"}}"));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteNumber("matched", hits.Count);
        });
    }

    /// <summary>
    /// At most 200 units of <paramref name="line"/> that hold the match, with as much before it as fits up to a quarter of the window: a hit in
    /// a long line shows where it was found, not the line's start.
    /// </summary>
    private static string Cut(string line, int at, int length)
    {
        if (line.Length <= HitUnits)
        {
            return line;
        }

        int start = Math.Clamp(at - ((HitUnits - Math.Min(length, HitUnits)) / 4), 0, line.Length - HitUnits);
        if (start > 0 && char.IsLowSurrogate(line[start]))
        {
            start--;
        }

        int end = Math.Min(line.Length, start + HitUnits);
        if (end < line.Length && char.IsHighSurrogate(line[end - 1]))
        {
            end--;
        }

        return line[start..end];
    }
}
