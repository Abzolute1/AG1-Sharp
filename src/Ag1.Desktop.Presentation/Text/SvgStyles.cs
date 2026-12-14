using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Gives each element of a model's drawing the styles its <c>style</c> elements and <c>style</c> attribute set, as presentation
/// attributes, so everything after reads attributes only and the renderer never sees CSS. The cascade is SVG's: a presentation
/// attribute is overridden by a stylesheet rule, a later rule overrides an earlier one of the same weight, an id rule a class rule,
/// a class rule an element rule, and the <c>style</c> attribute overrides them all. Only simple selectors are read: an element name,
/// <c>*</c>, <c>.class</c>, <c>#id</c>, those joined (<c>text.label</c>), and comma lists of them. Every other selector, every at-rule
/// (<c>@import</c>, <c>@font-face</c>, <c>@media</c>) and every value that fails <see cref="SvgCss.IsAllowedValue"/> is ignored,
/// rule by rule, and never a reason to refuse the drawing.
/// </summary>
internal sealed class SvgStyles
{
    /// <summary>The most selectors read from a drawing's stylesheets; any after them are ignored.</summary>
    public const int MaxSelectors = 2_000;

    /// <summary>
    /// The most rules looked at, classes looked up for them and declarations set, over all elements, before stylesheet rules stop being applied; enough for
    /// any drawing a model writes, and a bound on the work a hostile one can cause. Style attributes are applied whatever this says.
    /// </summary>
    public const int MaxWork = 4_000_000;

    // The most classes of one element looked up, and of one selector; a drawing's elements name one or two.
    private const int MaxClasses = 32;

    private readonly Dictionary<string, List<Rule>> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule>> _byClass = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule>> _byType = new(StringComparer.Ordinal);
    private readonly List<Rule> _any = [];
    private int _count;
    private long _work;

    private SvgStyles()
    {
    }

    /// <summary>Writes the styles of every element under <paramref name="root"/> as its presentation attributes, and removes its <c>style</c>.</summary>
    public static void Apply(XElement root)
    {
        var styles = new SvgStyles();
        foreach (XElement sheet in root.Descendants().Where(static e => e.Name.LocalName is "style" && SvgPruner.IsSvg(e.Name)))
        {
            string? type = (string?)sheet.Attribute("type");
            string? media = (string?)sheet.Attribute("media");
            if ((type is null || type.Trim().Equals("text/css", StringComparison.OrdinalIgnoreCase))
                && (media is null || media.Trim() is "" or "all" or "screen"))
            {
                styles.Read(sheet.Value);
            }
        }

        foreach (XElement element in root.DescendantsAndSelf())
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Rule rule in styles.Matching(element))
            {
                styles._work += rule.Declarations.Count;
                foreach ((string property, string value) in rule.Declarations)
                {
                    values[property] = value;
                }
            }

            if (element.Attribute("style") is { } style)
            {
                foreach ((string property, string value) in SvgCss.Declarations(SvgCss.Uncommented(style.Value)))
                {
                    values[property] = value;
                }

                style.Remove();
            }

            foreach ((string property, string value) in values)
            {
                element.SetAttributeValue(property, value);
            }
        }
    }

    /// <summary>The rules matching <paramref name="element"/>, lightest first and, of the same weight, in the order written.</summary>
    private List<Rule> Matching(XElement element)
    {
        var found = new List<Rule>();
        if (_count == 0 || _work > MaxWork)
        {
            return found;
        }

        var classes = new HashSet<string>(((string?)element.Attribute("class") ?? string.Empty).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Take(MaxClasses), StringComparer.Ordinal);
        string? id = (string?)element.Attribute("id");
        string type = element.Name.LocalName;
        if (id is not null && _byId.TryGetValue(id, out List<Rule>? byId))
        {
            found.AddRange(byId);
        }

        foreach (string name in classes)
        {
            if (_byClass.TryGetValue(name, out List<Rule>? byClass))
            {
                found.AddRange(byClass);
            }
        }

        if (_byType.TryGetValue(type, out List<Rule>? byType))
        {
            found.AddRange(byType);
        }

        found.AddRange(_any);

        // Each rule looked at counts once and once more for each class it looks up (2026-12-11): counted only once, a sheet of rules of
        // eight classes did eight times the work the bound allowed, a second and more on the desktop's UI thread.
        foreach (Rule rule in found)
        {
            _work += 1 + rule.Classes.Length;
        }

        found.RemoveAll(rule => !rule.Matches(type, id, classes));
        found.Sort(static (x, y) => x.Weight != y.Weight ? x.Weight.CompareTo(y.Weight) : x.Order.CompareTo(y.Order));
        return found;
    }

    /// <summary>Reads the rules of one stylesheet.</summary>
    private void Read(string sheet)
    {
        string css = SvgCss.Uncommented(sheet);
        int at = 0;
        while (at < css.Length && _count < MaxSelectors)
        {
            while (at < css.Length && char.IsWhiteSpace(css[at]))
            {
                at++;
            }

            int open = css.IndexOf('{', at);
            if (open < 0)
            {
                return;
            }

            // An at-rule with no block, such as @import or @charset, ends at its semicolon: ignored. Each search ends at the next
            // brace, so reading a stylesheet takes time in proportion to its length.
            int semicolon = css.IndexOf(';', at, open - at);
            if (at < css.Length && css[at] == '@' && semicolon >= 0)
            {
                at = semicolon + 1;
                continue;
            }

            string prelude = css[at..open].Trim();
            int close = Close(css, open, out bool nested);
            if (!prelude.StartsWith('@') && !nested)
            {
                Add(prelude, SvgCss.Declarations(css[(open + 1)..Math.Min(close, css.Length)]));
            }

            at = close + 1;
        }
    }

    /// <summary>Where the block opened at <paramref name="open"/> closes, blocks inside it skipped; the end when it does not.</summary>
    private static int Close(string css, int open, out bool nested)
    {
        nested = false;
        int depth = 0;
        for (int index = open; index < css.Length; index++)
        {
            if (css[index] == '{')
            {
                depth++;
                nested |= depth > 1;
            }
            else if (css[index] == '}' && --depth == 0)
            {
                return index;
            }
        }

        return css.Length;
    }

    private void Add(string prelude, List<(string Property, string Value)> declarations)
    {
        if (declarations.Count == 0)
        {
            return;
        }

        foreach (string text in prelude.Split(','))
        {
            if (_count >= MaxSelectors || Rule.Parse(text.Trim(), _count, declarations) is not { } rule)
            {
                continue;
            }

            _count++;
            List<Rule> bucket = rule.Id is { } id ? Bucket(_byId, id)
                : rule.Classes.Length > 0 ? Bucket(_byClass, rule.Classes[0])
                : rule.Type is { } type ? Bucket(_byType, type)
                : _any;
            bucket.Add(rule);
        }
    }

    private static List<Rule> Bucket(Dictionary<string, List<Rule>> buckets, string key)
    {
        if (!buckets.TryGetValue(key, out List<Rule>? bucket))
        {
            bucket = [];
            buckets[key] = bucket;
        }

        return bucket;
    }

    /// <summary>One simple selector and the declarations it sets.</summary>
    private sealed record Rule(string? Type, string[] Classes, string? Id, int Order, List<(string Property, string Value)> Declarations)
    {
        /// <summary>CSS's specificity as one number: ids, then classes, then element names.</summary>
        public int Weight { get; } = ((Id is null ? 0 : 1) * 1_000_000) + (Math.Min(Classes.Length, 999) * 1_000) + (Type is null ? 0 : 1);

        /// <summary>
        /// The rule <paramref name="text"/> is, when it is an element name or <c>*</c>, then any number of <c>.class</c> and at most
        /// one <c>#id</c>; null for anything else, such as a combinator, a pseudo-class or an attribute selector.
        /// </summary>
        public static Rule? Parse(string text, int order, List<(string Property, string Value)> declarations)
        {
            int at = 0;
            string? type = null;
            if (text.StartsWith('*'))
            {
                at = 1;
            }
            else if (Name(text, 0) is { Length: > 0 } name)
            {
                type = name;
                at = name.Length;
            }

            var classes = new List<string>();
            string? id = null;
            while (at < text.Length)
            {
                char mark = text[at];
                string part = Name(text, at + 1);
                if (part.Length == 0 || mark is not ('.' or '#') || (mark == '#' && id is not null))
                {
                    return null;
                }

                if (mark == '.')
                {
                    classes.Add(part);
                }
                else
                {
                    id = part;
                }

                at += part.Length + 1;
            }

            return at == 0 || classes.Count > MaxClasses ? null : new Rule(type, [.. classes], id, order, declarations);
        }

        public bool Matches(string type, string? id, HashSet<string> classes) =>
            (Type is null || string.Equals(Type, type, StringComparison.Ordinal))
            && (Id is null || string.Equals(Id, id, StringComparison.Ordinal))
            && Classes.All(classes.Contains);

        /// <summary>The CSS name at <paramref name="at"/>: a letter, <c>_</c> or <c>-</c>, then letters, digits, <c>_</c> and <c>-</c>.</summary>
        private static string Name(string text, int at)
        {
            int end = at;
            while (end < text.Length && (char.IsAsciiLetter(text[end]) || text[end] is '_' or '-' || (end > at && char.IsAsciiDigit(text[end]))))
            {
                end++;
            }

            return text[at..end];
        }
    }
}
