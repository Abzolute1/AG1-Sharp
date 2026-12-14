namespace Ag1.Desktop.Presentation.Text;

/// <summary>What a block of a model's Markdown is (plan revision 73, C15; v11 stage B).</summary>
public enum MarkdownBlockKind
{
    /// <summary>Text, its lines kept as the model broke them.</summary>
    Paragraph,

    /// <summary>A heading; its level is 1 to 6.</summary>
    Heading,

    /// <summary>An item of a bulleted list, or of a task list when it has a check box.</summary>
    Bullet,

    /// <summary>An item of a numbered list.</summary>
    Numbered,

    /// <summary>Code, exactly as written, with the language a fence names.</summary>
    Code,

    /// <summary>A table, with its header, its rows and its columns' alignment.</summary>
    Table,

    /// <summary>A horizontal rule.</summary>
    Rule,

    /// <summary>
    /// A picture an answer shows (images out of 2026-12-05): a Markdown image in a paragraph, where it stands. Its one run holds the caption
    /// and the address.
    /// </summary>
    Image,
}
