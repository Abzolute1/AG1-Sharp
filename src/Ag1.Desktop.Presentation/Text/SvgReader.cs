using System.Xml;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Reads a model's SVG into elements and attributes for <see cref="SvgCleaner"/>, refusing what could make reading itself
/// costly: no document type and so no entity of its own, nothing fetched, no more characters, elements or nesting than the
/// caps allow, the caps checked as it reads. Comments and processing instructions are not kept; character data only inside a <c>text</c>, whose characters are drawn, and a <c>style</c>, whose rules are read.
/// </summary>
internal static class SvgReader
{
    private const string Namespaces = "http://www.w3.org/2000/xmlns/";

    /// <summary>
    /// The document's root, or null with <paramref name="tooLarge"/> set when it has more elements or deeper nesting than the
    /// caps allow. Throws <see cref="XmlException"/> when it is not well-formed XML or holds a document type.
    /// </summary>
    public static XElement? Read(string source, out bool tooLarge)
    {
        tooLarge = false;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,

            // Zero would mean no limit here; with no document type there is no entity of the document's own to expand at all.
            MaxCharactersFromEntities = 1_024,
            MaxCharactersInDocument = SvgCleaner.MaxSourceCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = false,
        };

        // Models often write xlink:href without declaring xlink: the prefix is known before the document says it.
        var names = new NameTable();
        var spaces = new XmlNamespaceManager(names);
        spaces.AddNamespace("xlink", SvgPruner.Xlink.NamespaceName);
        using var text = new StringReader(source);
        using var reader = XmlReader.Create(text, settings, new XmlParserContext(names, spaces, null, XmlSpace.None));
        XElement? root = null;
        XElement? open = null;
        int count = 0;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                open = open?.Parent;
                continue;
            }

            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                if (open is not null && HoldsCharacters(open))
                {
                    open.Add(new XText(reader.Value));
                }

                continue;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (++count > SvgCleaner.MaxElements || reader.Depth >= SvgCleaner.MaxDepth)
            {
                tooLarge = true;
                return null;
            }

            var element = new XElement(XName.Get(reader.LocalName, reader.NamespaceURI));
            bool empty = reader.IsEmptyElement;
            for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                if (!string.Equals(reader.NamespaceURI, Namespaces, StringComparison.Ordinal))
                {
                    element.SetAttributeValue(XName.Get(reader.LocalName, reader.NamespaceURI), reader.Value);
                }
            }

            if (open is null)
            {
                root = element;
            }
            else
            {
                open.Add(element);
            }

            if (!empty)
            {
                open = element;
            }
        }

        return root;
    }

    /// <summary>Whether character data in <paramref name="element"/> is kept: it is in a <c>text</c> or a <c>style</c>.</summary>
    private static bool HoldsCharacters(XElement element) =>
        element.AncestorsAndSelf().Any(static e => e.Name.LocalName is "text" or "style");
}
