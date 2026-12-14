namespace Ag1.ToolHost.Tools.Web;

/// <summary>What one token of an HTML document is.</summary>
internal enum HtmlTokenKind
{
    /// <summary>Text between tags, its character references decoded.</summary>
    Text,

    /// <summary>An opening tag, with its attributes.</summary>
    Start,

    /// <summary>A closing tag.</summary>
    End,
}
