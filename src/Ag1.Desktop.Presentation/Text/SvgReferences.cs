using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Whether drawing a cleaned SVG takes a bounded amount of work. A <c>use</c>, a gradient's href and a <c>url(#id)</c> each
/// draw or read another part of the drawing again, so a few elements can stand for millions (ten groups of ten uses of the
/// group before) or for an endless loop (a group that uses itself). The renderer would do that work on the window's thread,
/// so a drawing whose elements, counted with every reference followed, pass <see cref="SvgCleaner.MaxDrawnElements"/>, or whose
/// references loop or chain too deep, is refused as too large.
/// </summary>
internal sealed class SvgReferences
{
    // Each step follows a child or a reference; nesting is at most MaxDepth, so this leaves room for chains of references only.
    private const int MaxSteps = 256;

    private readonly Dictionary<string, XElement> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, long> _costs = [];
    private readonly HashSet<XElement> _open = [];
    private bool _endless;

    private SvgReferences(XElement root)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if ((string?)element.Attribute("id") is { } id)
            {
                _ids.TryAdd(id, element);
            }
        }
    }

    /// <summary>Whether <paramref name="root"/>'s references end, and draw no more than the cap of elements in all.</summary>
    public static bool AreBounded(XElement root)
    {
        var references = new SvgReferences(root);
        long cost = references.Cost(root, 0);
        return !references._endless && cost <= SvgCleaner.MaxDrawnElements;
    }

    /// <summary>The ids an element refers to: its href and every <c>url(#id)</c> in its attributes, its style included.</summary>
    private static IEnumerable<string> Targets(XElement element)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            string value = attribute.Value;
            if (attribute.Name == SvgPruner.Xlink + "href" && value.StartsWith('#'))
            {
                yield return value[1..];
                continue;
            }

            for (int at = value.IndexOf("url(", StringComparison.OrdinalIgnoreCase); at >= 0; at = value.IndexOf("url(", at + 4, StringComparison.OrdinalIgnoreCase))
            {
                int end = value.IndexOf(')', at);
                string inner = end < 0 ? string.Empty : value[(at + 4)..end].Trim().Trim('"', '\'');
                if (inner.StartsWith('#'))
                {
                    yield return inner[1..];
                }
            }
        }
    }

    /// <summary>How many elements drawing <paramref name="element"/> takes, every reference followed, held at one over the cap.</summary>
    private long Cost(XElement element, int steps)
    {
        const long Limit = SvgCleaner.MaxDrawnElements + 1L;
        if (_costs.TryGetValue(element, out long known))
        {
            return known;
        }

        if (steps > MaxSteps || !_open.Add(element))
        {
            _endless = true;
            return Limit;
        }

        long total = 1;
        foreach (XElement child in element.Elements())
        {
            total = Math.Min(Limit, total + Cost(child, steps + 1));
        }

        foreach (string id in Targets(element))
        {
            if (_ids.TryGetValue(id, out XElement? target))
            {
                total = Math.Min(Limit, total + Cost(target, steps + 1));
            }
        }

        _open.Remove(element);
        _costs[element] = total;
        return total;
    }
}
