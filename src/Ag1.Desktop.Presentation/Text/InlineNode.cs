namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A node of one block's inline text while <see cref="InlineParser"/> reads it: text, code, a link, or a span of strong,
/// emphasised or struck text holding other nodes. A text node that is a run of <c>*</c>, <c>_</c> or <c>~</c> is also on the
/// list of delimiters, and one that is <c>[</c> or <c>![</c> on the list of brackets, as CommonMark's algorithm keeps them.
/// </summary>
internal sealed class InlineNode
{
    public InlineNode(InlineKind kind, string text = "")
    {
        Kind = kind;
        Text = text;
    }

    public InlineKind Kind { get; set; }

    public string Text { get; set; }

    /// <summary>A link's address.</summary>
    public string? Target { get; set; }

    public InlineNode? Parent { get; set; }

    public InlineNode? Previous { get; set; }

    public InlineNode? Next { get; set; }

    public InlineNode? First { get; set; }

    public InlineNode? Last { get; set; }

    /// <summary>The delimiter's character, or <c>\0</c> for a node that is not one.</summary>
    public char Delimiter { get; set; }

    /// <summary>How many of its characters are left to match.</summary>
    public int Count { get; set; }

    /// <summary>How many it had, for the rule of three.</summary>
    public int Original { get; set; }

    public bool CanOpen { get; set; }

    public bool CanClose { get; set; }

    public InlineNode? PreviousDelimiter { get; set; }

    public InlineNode? NextDelimiter { get; set; }

    /// <summary>Whether it is a <c>[</c> or <c>![</c> still on the bracket list.</summary>
    public bool IsBracket { get; set; }

    /// <summary>Whether a bracket opens an image.</summary>
    public bool IsImage { get; set; }

    /// <summary>The bracket opened before this one.</summary>
    public InlineNode? PreviousBracket { get; set; }

    /// <summary>The last delimiter before this bracket: emphasis in a link's text is matched above it.</summary>
    public InlineNode? DelimiterBottom { get; set; }

    /// <summary>The order in which brackets were opened, so that a link deactivates the ones before it.</summary>
    public int Order { get; set; }

    /// <summary>Appends <paramref name="child"/> as this node's last child.</summary>
    public void Append(InlineNode child)
    {
        child.Parent = this;
        child.Previous = Last;
        child.Next = null;
        if (Last is null)
        {
            First = child;
        }
        else
        {
            Last.Next = child;
        }

        Last = child;
    }

    /// <summary>Takes this node out of its parent's children.</summary>
    public void Detach()
    {
        if (Previous is null)
        {
            if (Parent is not null)
            {
                Parent.First = Next;
            }
        }
        else
        {
            Previous.Next = Next;
        }

        if (Next is null)
        {
            if (Parent is not null)
            {
                Parent.Last = Previous;
            }
        }
        else
        {
            Next.Previous = Previous;
        }

        Parent = null;
        Previous = null;
        Next = null;
    }

    /// <summary>Puts <paramref name="node"/> right after this one, in the same parent.</summary>
    public void InsertAfter(InlineNode node)
    {
        node.Parent = Parent;
        node.Previous = this;
        node.Next = Next;
        if (Next is null)
        {
            if (Parent is not null)
            {
                Parent.Last = node;
            }
        }
        else
        {
            Next.Previous = node;
        }

        Next = node;
    }

    /// <summary>Moves the siblings after this node and before <paramref name="end"/> (or to the end, when null) into <paramref name="into"/>.</summary>
    public void MoveFollowingInto(InlineNode into, InlineNode? end)
    {
        InlineNode? current = Next;
        while (current is not null && !ReferenceEquals(current, end))
        {
            InlineNode? following = current.Next;
            current.Detach();
            into.Append(current);
            current = following;
        }
    }
}
