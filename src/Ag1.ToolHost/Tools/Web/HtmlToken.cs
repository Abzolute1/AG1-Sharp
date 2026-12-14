namespace Ag1.ToolHost.Tools.Web;

/// <summary>One token: a tag's name in lower case, or a run of text.</summary>
internal sealed record HtmlToken(HtmlTokenKind Kind, string Name, string Text, IReadOnlyDictionary<string, string> Attributes, bool SelfClosing)
{
    private static readonly Dictionary<string, string> NoAttributes = [];

    public static HtmlToken TextOf(string text) => new(HtmlTokenKind.Text, string.Empty, text, NoAttributes, SelfClosing: false);

    /// <summary>An attribute's value, or null.</summary>
    public string? Attribute(string name) => Attributes.TryGetValue(name, out string? value) ? value : null;

    /// <summary>Whether the <c>class</c> attribute lists <paramref name="name"/>.</summary>
    public bool HasClass(string name) =>
        Attribute("class") is { } classes && classes.Split((char[])[' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries).Contains(name, StringComparer.Ordinal);
}
