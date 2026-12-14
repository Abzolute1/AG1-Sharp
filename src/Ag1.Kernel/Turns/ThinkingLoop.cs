namespace Ag1.Kernel.Turns;

/// <summary>
/// Whether a model's thinking has fallen into a loop (the live campaign of 2026-12-04, row D-P8-71): the local Qwen 3.6 35B-A3B
/// thought for 32,768 tokens and twelve minutes, its last 3,000 lines a handful of sentences such as "Let me read it." said again
/// and again, and the turn ended with nothing. The thinking is cut into sentences and lines; once the latest
/// <see cref="Window"/> of them that are not trivial hold at most <see cref="MostDistinct"/> different ones, the thinking is a loop.
/// The loop seen cycled through 12 sentences and trips it after about 33,000 of its 112,000 characters; in none of the campaign's
/// other recorded thoughts did 80 sentences hold fewer than 21 different ones.
/// </summary>
internal sealed class ThinkingLoop
{
    /// <summary>How many of the latest sentences are compared.</summary>
    public const int Window = 80;

    /// <summary>The most different sentences a window of a loop holds.</summary>
    public const int MostDistinct = 16;

    /// <summary>A sentence shorter than this, such as a brace or a fence, is not counted.</summary>
    private const int ShortestCounted = 4;

    private readonly Queue<string> _latest = new();
    private readonly System.Text.StringBuilder _open = new();

    /// <summary>Takes the next piece of thinking; true once the thinking is a loop.</summary>
    public bool See(string thinking)
    {
        ArgumentNullException.ThrowIfNull(thinking);
        bool looping = false;
        foreach (char character in thinking)
        {
            _open.Append(character);
            bool ends = character == '\n' || (character == ' ' && _open.Length > 1 && _open[^2] is '.' or '?' or '!');
            if (ends)
            {
                looping |= Close();
            }
        }

        return looping;
    }

    private bool Close()
    {
        string sentence = _open.ToString().Trim();
        _open.Clear();
        if (sentence.Length < ShortestCounted)
        {
            return false;
        }

        _latest.Enqueue(sentence);
        if (_latest.Count > Window)
        {
            _latest.Dequeue();
        }

        return _latest.Count == Window && _latest.Distinct(StringComparer.Ordinal).Count() <= MostDistinct;
    }
}
