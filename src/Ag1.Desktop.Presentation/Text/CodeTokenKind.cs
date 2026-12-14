namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// What a piece of code is, for v11's greyscale highlighting: the view draws each in a weight and one of three greys, never a
/// hue, so code reads as structure without colour.
/// </summary>
public enum CodeTokenKind
{
    /// <summary>Names and anything else: the text colour.</summary>
    Plain,

    /// <summary>A keyword of the language, or a markup tag's name: the text colour, semibold.</summary>
    Keyword,

    /// <summary>A string or a character: the secondary grey.</summary>
    Quoted,

    /// <summary>A comment: the quietest grey.</summary>
    Comment,

    /// <summary>A number: the text colour.</summary>
    Number,

    /// <summary>Operators and brackets: the secondary grey.</summary>
    Punctuation,
}
