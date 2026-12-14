namespace Ag1.ToolHost.Strength;

/// <summary>What a token of JavaScript source is, as far as a strength check needs to know.</summary>
internal enum JsTokenKind
{
    /// <summary>A name or a keyword, a private name (<c>#x</c>) among them.</summary>
    Identifier,

    /// <summary>A numeric literal.</summary>
    Number,

    /// <summary>A string literal, quotes included.</summary>
    String,

    /// <summary>A piece of a template literal's text: from <c>`</c> or <c>}</c> up to <c>${</c> or the closing <c>`</c>, both included.</summary>
    Template,

    /// <summary>A regular expression literal, its flags included.</summary>
    Regex,

    /// <summary>An operator or other punctuation.</summary>
    Punctuator,
}
