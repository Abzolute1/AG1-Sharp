namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Reads a web page into Markdown (plan revision 76, design notes C21): a small tree of the page,
/// what is never content left out (scripts, styles, navigation, headers, footers, asides, forms, hidden elements), the text
/// taken from <c>main</c>, else <c>article</c>, else <c>body</c>, with headings, lists, links, code blocks, tables and
/// paragraphs keeping their shape. Bounded like the tokenizer; never fails on malformed markup.
/// </summary>
internal static class PageReader
{
    /// <summary>The deepest a tree is built; deeper elements become children of the deepest one.</summary>
    public const int MaxDepth = 256;

    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal)
    {
        "script", "style", "noscript", "template", "svg", "math", "nav", "header", "footer", "aside", "form", "button",
        "input", "select", "textarea", "iframe", "canvas", "object", "embed", "dialog", "menu", "head",
    };

    private static readonly HashSet<string> Void = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
    };

    internal static readonly HashSet<string> Blocks = new(StringComparer.Ordinal)
    {
        "p", "div", "section", "article", "main", "blockquote", "figure", "figcaption", "dl", "dt", "dd", "address", "details", "summary",
        "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "pre", "table", "tr", "hr",
    };

    /// <summary>
    /// Words that mark a page's furniture by its class or id (2026-12-03): sidebars, link boxes, sharing, cookies, comments, the
    /// edit links and reference marks of a wiki. An element with a class or id that is one of them is left out; one that starts with
    /// a word of <see cref="FurniturePrefixes"/> and a dash too. A <c>main</c>, <c>article</c> or <c>body</c> is never furniture.
    /// </summary>
    private static readonly string[] Furniture =
    [
        "sidebar", "navbox", "navbar", "breadcrumb", "breadcrumbs", "related", "share", "sharing", "social", "cookie", "cookies", "consent",
        "newsletter", "advert", "advertisement", "ads", "promo", "subscribe", "comments", "comment", "site-footer", "site-header", "masthead",
        "skip-link", "mw-editsection", "mw-jump-link", "noprint", "toc", "printfooter", "catlinks", "reference", "reflist", "references",
        "mw-references-wrap", "footer", "visually-hidden", "sr-only", "ambox", "metadata", "hatnote", "shortdescription", "mw-empty-elt",
        "navigation-not-searchable", "sistersitebox", "headerlink",
    ];

    /// <summary>Words whose dashed forms are furniture too, such as <c>cookie-banner</c> or <c>share-buttons</c>.</summary>
    private static readonly string[] FurniturePrefixes = ["cookie", "consent", "share", "social", "newsletter", "related", "advert", "navbox", "breadcrumb", "subscribe", "promo"];

    /// <summary>The page's title and its text as Markdown.</summary>
    public static (string Title, string Text) Read(string html, Uri page)
    {
        PageText read = ReadPage(html, page);
        return (read.Title, read.Text);
    }

    /// <summary>The page's title, its text as Markdown, the site's name for itself and the day it says it was published.</summary>
    public static PageText ReadPage(string html, Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Node document = Build(HtmlTokenizer.Tokenize(html));
        string title = Title(document);
        Node content = Largest(document, "main") ?? Largest(document, "article") ?? Find(document, "body") ?? document;
        var writer = new MarkdownWriter(page);
        writer.Write(content);
        return new PageText(title, writer.Result(), PageFacts.Site(All(document)), PageFacts.Published(All(document), html));
    }

    private static Node Build(List<HtmlToken> tokens)
    {
        var root = new Node("#document", new Dictionary<string, string>(StringComparer.Ordinal));
        var open = new List<Node> { root };
        foreach (HtmlToken token in tokens)
        {
            Node current = open[^1];
            switch (token.Kind)
            {
                case HtmlTokenKind.Text:
                    current.Children.Add(new Node("#text", new Dictionary<string, string>(StringComparer.Ordinal)) { Text = token.Text });
                    break;
                case HtmlTokenKind.Start:
                    // A block closes an open paragraph, and an item the item before it, as browsers do.
                    if (Blocks.Contains(token.Name) && Last(open, "p") is { } paragraph && !open.Skip(paragraph + 1).Any(static node => node.Name is "div" or "td" or "li" or "blockquote"))
                    {
                        open.RemoveRange(paragraph, open.Count - paragraph);
                        current = open[^1];
                    }

                    if (token.Name is "li" or "dt" or "dd" && Last(open, token.Name) is { } item && !open.Skip(item + 1).Any(static node => node.Name is "ul" or "ol" or "dl"))
                    {
                        open.RemoveRange(item, open.Count - item);
                        current = open[^1];
                    }

                    var element = new Node(token.Name, token.Attributes);
                    current.Children.Add(element);
                    if (!token.SelfClosing && !Void.Contains(token.Name) && open.Count < MaxDepth)
                    {
                        open.Add(element);
                    }

                    break;
                case HtmlTokenKind.End:
                    if (Last(open, token.Name) is { } at && at > 0)
                    {
                        open.RemoveRange(at, open.Count - at);
                    }

                    break;
            }
        }

        return root;
    }

    private static int? Last(List<Node> open, string name)
    {
        for (int index = open.Count - 1; index > 0; index--)
        {
            if (string.Equals(open[index].Name, name, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return null;
    }

    private static string Title(Node document)
    {
        foreach (Node meta in All(document).Where(static node => string.Equals(node.Name, "meta", StringComparison.Ordinal)))
        {
            if ((meta.Attribute("property") ?? meta.Attribute("name")) is "og:title" or "twitter:title" && meta.Attribute("content") is { Length: > 0 } content)
            {
                return content.Trim();
            }
        }

        return Find(document, "title") is { } title ? string.Concat(title.Children.Select(static child => child.Text)).Trim() : string.Empty;
    }

    private static Node? Largest(Node document, string name) =>
        All(document).Where(node => string.Equals(node.Name, name, StringComparison.Ordinal) || (string.Equals(name, "main", StringComparison.Ordinal) && string.Equals(node.Attribute("role"), "main", StringComparison.Ordinal)))
            .Select(static node => (Node: node, Length: TextLength(node)))
            .Where(static candidate => candidate.Length > 0)
            .OrderByDescending(static candidate => candidate.Length)
            .Select(static candidate => candidate.Node)
            .FirstOrDefault();

    private static Node? Find(Node document, string name) => All(document).FirstOrDefault(node => string.Equals(node.Name, name, StringComparison.Ordinal));

    private static IEnumerable<Node> All(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Node node = stack.Pop();
            yield return node;
            for (int index = node.Children.Count - 1; index >= 0; index--)
            {
                stack.Push(node.Children[index]);
            }
        }
    }

    /// <summary>The characters of text under <paramref name="node"/> that would be written, what is dropped left out.</summary>
    private static int TextLength(Node node)
    {
        int length = 0;
        var stack = new Stack<Node>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            Node next = stack.Pop();
            if (IsDropped(next))
            {
                continue;
            }

            length += next.Text.Length;
            foreach (Node child in next.Children)
            {
                stack.Push(child);
            }
        }

        return length;
    }

    internal static bool IsDropped(Node node) =>
        Dropped.Contains(node.Name)
        || (node.Name is not ("main" or "article" or "body") && (IsFurniture(node.Attribute("class")) || IsFurniture(node.Attribute("id"))))
        || node.Attributes.ContainsKey("hidden")
        || string.Equals(node.Attribute("aria-hidden"), "true", StringComparison.OrdinalIgnoreCase)
        || node.Attribute("role")?.ToLowerInvariant() is "navigation" or "banner" or "contentinfo" or "search" or "dialog" or "alertdialog" or "menu" or "menubar";

    /// <summary>Whether a class or id names furniture: one of its words is a word of <see cref="Furniture"/>, or a dashed form of a prefix.</summary>
    private static bool IsFurniture(string? names) =>
        names is { Length: > 0 and <= 512 }
        && names.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(static name =>
            Furniture.Any(word => string.Equals(name, word, StringComparison.Ordinal)) || FurniturePrefixes.Any(word => name.StartsWith(word + "-", StringComparison.Ordinal)));

    /// <summary>What a page reads as.</summary>
    internal sealed record PageText(string Title, string Text, string? Site, string? Published);

    internal sealed class Node(string name, IReadOnlyDictionary<string, string> attributes)
    {
        public string Name { get; } = name;

        public IReadOnlyDictionary<string, string> Attributes { get; } = attributes;

        public List<Node> Children { get; } = [];

        public string Text { get; init; } = string.Empty;

        public string? Attribute(string key) => Attributes.TryGetValue(key, out string? value) ? value : null;
    }
}
