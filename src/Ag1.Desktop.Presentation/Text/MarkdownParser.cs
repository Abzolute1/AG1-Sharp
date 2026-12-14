namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The blocks of a model's Markdown (plan revision 73, C15; v11 stage B): headings, paragraphs with their line breaks, nested
/// bulleted, numbered and task lists, quotations, fenced code with its language, GitHub's tables with their alignment, and
/// rules, each block's text read by <see cref="MarkdownInlines"/>. Markup the parser does not know, HTML among it, stays text,
/// so nothing the model writes is lost, hidden, or run. It never fails: every input has a reading, in time linear in it.
/// </summary>
public static class MarkdownParser
{
    /// <summary>The blocks of <paramref name="markdown"/>, in order.</summary>
    public static IReadOnlyList<MarkdownBlock> Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var reader = new MarkdownBlockReader();
        reader.Read(markdown, 0);
        reader.Finish();
        return [.. reader.Blocks.Select(static block => block.Block)];
    }
}
