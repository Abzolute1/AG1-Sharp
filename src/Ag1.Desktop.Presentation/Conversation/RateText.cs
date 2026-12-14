using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// How a turn's speed is said (plan revision 75, C18). With the server's own figures for every answer: the tokens it
/// generated over the time it spent generating them, and apart from that the prompt it read and how long that took, for
/// example <c>285 tokens · 44.8 tokens/s · read 7,252 tokens in 18.5 s</c>. Without them, as a provider that reports no
/// timings leaves it: the output tokens over the time from each request to its response, named for what it is.
/// </summary>
public static class RateText
{
    /// <summary>The speed of <paramref name="answers"/> together; empty when there is nothing to say.</summary>
    public static string Of(IReadOnlyList<AnswerItem> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (answers.Count > 0 && answers.All(static answer => answer.Timing is not null))
        {
            int generated = answers.Sum(static answer => answer.Timing!.Generated);
            long generating = answers.Sum(static answer => answer.Timing!.GeneratedMicros);
            int prompt = answers.Sum(static answer => answer.Timing!.PromptTokens);
            long reading = answers.Sum(static answer => answer.Timing!.PromptMicros);
            string said = string.Create(CultureInfo.CurrentCulture, $"{generated:N0} tokens");
            if (generating > 0)
            {
                said += " · " + PerSecond(generated, generating);
            }

            return prompt > 0 ? said + string.Create(CultureInfo.CurrentCulture, $" · read {prompt:N0} tokens in {reading / 1_000_000.0:0.0} s") : said;
        }

        long elapsed = answers.Sum(static answer => answer.ElapsedMs);
        int tokens = answers.Sum(static answer => answer.OutputTokens);
        return elapsed > 0
            ? string.Create(CultureInfo.CurrentCulture, $"{tokens:N0} tokens in {elapsed / 1000.0:0.0} s, {tokens * 1000.0 / elapsed:0} tokens/s overall")
            : string.Empty;
    }

    /// <summary>A decode rate, for example <c>44.8 tokens/s</c>; empty before any time was spent generating.</summary>
    public static string PerSecond(int generated, long generatingMicros) =>
        generatingMicros > 0 ? string.Create(CultureInfo.CurrentCulture, $"{generated * 1_000_000.0 / generatingMicros:0.0} tokens/s") : string.Empty;
}
