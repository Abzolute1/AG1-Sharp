namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The styled runs of one block's text (v11 stage B): <c>`code`</c>, <c>**strong**</c> and <c>__strong__</c>,
/// <c>*emphasis*</c> and <c>_emphasis_</c>, <c>~~strike~~</c>, <c>[text](address)</c> and images by their words,
/// <c>&lt;autolinks&gt;</c> and bare <c>https://</c> addresses, and backslash escapes, read as CommonMark and GitHub read
/// them. A marker without its partner is text, as written. Reading is linear in the text, whatever it holds.
/// </summary>
public static class MarkdownInlines
{
    /// <summary>The runs of <paramref name="text"/>.</summary>
    public static IReadOnlyList<MarkdownRun> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? [] : InlineParser.Parse(text);
    }
}
