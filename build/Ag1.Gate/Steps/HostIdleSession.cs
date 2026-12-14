using System.Globalization;
using System.Text;

namespace Ag1.Gate.Steps;

/// <summary>
/// Design spec §10.6, "Idle working set: Host ≤ 150 MB after a 50-turn fake session" (plan revision 129,
/// design notes H8): one console conversation of <see cref="Turns"/> prompts through the published client,
/// each answered by a transcript's text reply, after which the published Host's working set is read.
/// </summary>
internal static class HostIdleSession
{
    /// <summary>The turns of the session.</summary>
    public const int Turns = 50;

    /// <summary>The budget's limit, in MiB (the plan's MB read as 2^20 bytes, the stricter reading of the two).</summary>
    public const double MaxWorkingSetMegabytes = 150;

    /// <summary>The transcript: one text reply for each turn, without request digests (a real Host's requests carry its own key).</summary>
    public static string Transcript()
    {
        var text = new StringBuilder("{\"format\":\"ag1s-transcript\",\"version\":1,\"seed\":1}\n");
        for (int turn = 1; turn <= Turns; turn++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{{\"expectRequestDigest\":null,\"respond\":[{{\"event\":\"text-delta\",\"text\":\"{Answer(turn)}\"}},{{\"event\":\"usage\",\"input\":100,\"output\":10}},{{\"event\":\"stop\",\"reason\":\"EndTurn\"}}]}}\n");
        }

        return text.ToString();
    }

    /// <summary>What is typed at the console: one prompt for each turn, then the empty line that ends the conversation.</summary>
    public static string Typed()
    {
        var text = new StringBuilder();
        for (int turn = 1; turn <= Turns; turn++)
        {
            text.Append(CultureInfo.InvariantCulture, $"Question {turn}\n");
        }

        return text.Append('\n').ToString();
    }

    /// <summary>How many of the turns' answers <paramref name="output"/> shows.</summary>
    public static int Answered(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return Enumerable.Range(1, Turns).Count(turn => output.Contains(Answer(turn), StringComparison.Ordinal));
    }

    private static string Answer(int turn) => string.Create(CultureInfo.InvariantCulture, $"Answer {turn} of the idle session.");
}
