using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The runs of a block's inline tree: each leaf with the styles of the spans that hold it, neighbours of one style made one.
/// The walk keeps its own stack, so text nested ten thousand spans deep is read like any other.
/// </summary>
internal static class InlineRuns
{
    public static IReadOnlyList<MarkdownRun> Of(InlineNode root)
    {
        var runs = new List<(MarkdownRun Style, StringBuilder Text)>();
        var pending = new Stack<(InlineNode Node, MarkdownRun Style)>();
        Push(root, new MarkdownRun(string.Empty), pending);
        while (pending.Count > 0)
        {
            (InlineNode node, MarkdownRun style) = pending.Pop();
            switch (node.Kind)
            {
                case InlineKind.Text when node.Text.Length > 0:
                    Add(runs, style, node.Text);
                    break;
                case InlineKind.Code:
                    Add(runs, style with { Code = true }, node.Text);
                    break;
                case InlineKind.Strong:
                    Push(node, style with { Bold = true }, pending);
                    break;
                case InlineKind.Emphasis:
                    Push(node, style with { Italic = true }, pending);
                    break;
                case InlineKind.Strike:
                    Push(node, style with { Strike = true }, pending);
                    break;
                case InlineKind.Image:
                    // A picture is one run of its own, its caption's plain text, never joined to a neighbour (images out of 2026-12-05).
                    runs.Add((style with { Target = node.Target ?? string.Empty, Image = true }, new StringBuilder(Caption(node))));
                    break;
                case InlineKind.Link:
                    // A link in a link's text keeps the outer address, the one the reader sees the words of.
                    Push(node, style.Target is null ? style with { Target = node.Target ?? string.Empty } : style, pending);
                    break;
            }
        }

        return [.. runs.Select(static run => run.Style with { Text = run.Text.ToString() })];
    }

    /// <summary>The plain text under <paramref name="picture"/>: its caption as a reader says it.</summary>
    private static string Caption(InlineNode picture)
    {
        var text = new StringBuilder();
        var pending = new Stack<InlineNode>();
        for (InlineNode? child = picture.Last; child is not null; child = child.Previous)
        {
            pending.Push(child);
        }

        while (pending.Count > 0)
        {
            InlineNode node = pending.Pop();
            if (node.Kind is InlineKind.Text or InlineKind.Code)
            {
                text.Append(node.Text);
            }

            for (InlineNode? child = node.Last; child is not null; child = child.Previous)
            {
                pending.Push(child);
            }
        }

        return text.ToString();
    }

    private static void Push(InlineNode parent, MarkdownRun style, Stack<(InlineNode Node, MarkdownRun Style)> pending)
    {
        for (InlineNode? child = parent.Last; child is not null; child = child.Previous)
        {
            pending.Push((child, style));
        }
    }

    private static void Add(List<(MarkdownRun Style, StringBuilder Text)> runs, MarkdownRun style, string text)
    {
        if (runs.Count > 0 && !style.Code && !runs[^1].Style.Code && !runs[^1].Style.Image && runs[^1].Style.SameStyle(style))
        {
            runs[^1].Text.Append(text);
            return;
        }

        runs.Add((style, new StringBuilder(text)));
    }
}
