namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What a step gave, ready for its opened row (<see cref="WorkResults"/>).</summary>
/// <param name="Heading">How it ended or what it found, in words: "Finished", "Failed, exit code 1", "3 matches in 2 files"; empty for none.</param>
/// <param name="Lines">Its lines: output, hits or lines read.</param>
/// <param name="Note">What else to know, in words: that the output was cut, that the search stopped at its limit; empty for nothing.</param>
/// <param name="Tail">Whether the lines are the end of something longer, so that the last of them show first.</param>
internal sealed record WorkResult(string Heading, IReadOnlyList<WorkResultLine> Lines, string Note, bool Tail = false)
{
    /// <summary>A step that gave nothing to show.</summary>
    public static WorkResult Nothing { get; } = new(string.Empty, [], string.Empty);
}
