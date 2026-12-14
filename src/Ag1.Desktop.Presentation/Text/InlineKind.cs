namespace Ag1.Desktop.Presentation.Text;

/// <summary>What an <see cref="InlineNode"/> is.</summary>
internal enum InlineKind
{
    /// <summary>The block's whole text.</summary>
    Root,

    /// <summary>Text as written.</summary>
    Text,

    /// <summary>Inline code.</summary>
    Code,

    /// <summary>Strong text.</summary>
    Strong,

    /// <summary>Emphasised text.</summary>
    Emphasis,

    /// <summary>Struck text.</summary>
    Strike,

    /// <summary>A link, its text its children.</summary>
    Link,

    /// <summary>A picture, <c>![caption](address)</c>, its caption its children (images out of 2026-12-05).</summary>
    Image,
}
