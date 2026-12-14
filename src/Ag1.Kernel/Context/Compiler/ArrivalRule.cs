namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// Which tool results are shaped when they arrive (context pass 2B; audit 2026-12-02, section R, decision 1): a result at least as large as
/// its tool's threshold never enters the view whole. It is kept whole in the store and shown as its head, its tail, a map of the lines that
/// matter and a one-call way to read any part, from the first request that shows it, so nothing appended later has to be rewritten to
/// make room for it. Smaller results are left exactly as they are.
/// </summary>
/// <remarks>
/// The thresholds, in UTF-8 bytes of the result's text (about three bytes to a token): command and search output at 8 KiB, where a log's
/// head, its tail and its error lines carry what matters (audit T9); a web page at 12 KiB; a file the model chose to read at 24 KiB, since
/// it usually needs the text itself; anything else at 16 KiB. What the model read back from the store with <c>artifact</c> is never shaped:
/// it asked for exactly that part.
/// </remarks>
internal static class ArrivalRule
{
    /// <summary>The threshold of a tool's results, in UTF-8 bytes; <see cref="int.MaxValue"/> for a tool whose results are never shaped.</summary>
    public static int Threshold(string tool) => tool switch
    {
        "artifact" => int.MaxValue,
        "shell" or "job" or "check" or "grep" or "find" or "ls" => 8 * 1024,
        "web_fetch" => 12 * 1024,
        "read" => 24 * 1024,
        _ => 16 * 1024,
    };

    /// <summary>Whether a result of <paramref name="tool"/> with <paramref name="bytes"/> bytes of text is shaped when it arrives.</summary>
    public static bool Shapes(string tool, long bytes) => bytes >= Threshold(tool);

    /// <summary>
    /// The most lines a command's result shows whole (2026-12-11): what is shown is bounded by lines as well as by bytes, and 7,000 empty
    /// lines are 7 KB. A result of more lines is shaped as a large one is; one this long is at least 2 KB, so its text is always stored.
    /// </summary>
    public const int MostLines = 2_000;

    /// <summary>Whether a result of <paramref name="tool"/> whose text is <paramref name="text"/> has too many lines to be shown whole.</summary>
    public static bool ShapesLines(string tool, string text) => ShapedText.Command(tool) && text.AsSpan().Count('\n') > MostLines;
}
