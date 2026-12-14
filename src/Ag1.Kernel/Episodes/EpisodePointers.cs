using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Episodes;

/// <summary>
/// The tail's <c>&lt;episodes&gt;</c> (P4.4 contract 5; plan revision 38, R7): at most 3 closed episodes that score at
/// least 20 for the user's message, one line each, <c>{id} [{outcome}] {title}: {claims}</c>, the section at most
/// 2,400 UTF-16 units. A line that does not fit is cut, and the section ends there.
/// </summary>
internal static class EpisodePointers
{
    public const int Most = 3;
    public const int Threshold = 20;
    public const int Units = 2_400;

    public static IReadOnlyList<string> Lines(IReadOnlyList<(EpisodeText Text, int Score)> ranked)
    {
        var lines = new List<string>(Most);
        int left = Units;
        foreach ((EpisodeText text, int _) in ranked.Where(static pair => pair.Score >= Threshold).Take(Most))
        {
            int room = lines.Count == 0 ? left : left - 1;
            string line = TailProjections.OneLine($"{text.Episode.EpisodeId} [{text.Episode.Outcome}] {text.Episode.Title}: {string.Join("; ", text.Claims)}");
            if (line.Length > room)
            {
                int cut = room > 0 && char.IsHighSurrogate(line[room - 1]) ? room - 1 : room;
                if (cut > 0)
                {
                    lines.Add(line[..cut]);
                }

                break;
            }

            lines.Add(line);
            left = room - line.Length;
        }

        return lines;
    }
}
