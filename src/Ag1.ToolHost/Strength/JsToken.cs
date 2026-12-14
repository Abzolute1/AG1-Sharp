using System.Runtime.InteropServices;

namespace Ag1.ToolHost.Strength;

/// <summary>One token: its kind, where it starts in the text, how long it is, and the line it starts on, counted from 1.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Start">Its first character's index in the text.</param>
/// <param name="Length">How many characters it has.</param>
/// <param name="Line">The line it starts on, counted from 1.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct JsToken(JsTokenKind Kind, int Start, int Length, int Line)
{
    /// <summary>The index just after it.</summary>
    public int End => Start + Length;

    /// <summary>Its text in <paramref name="source"/>.</summary>
    public string Text(string source) => source.Substring(Start, Length);

    /// <summary>Whether it is the punctuator or name <paramref name="text"/>.</summary>
    public bool Is(string source, string text) =>
        Kind is JsTokenKind.Punctuator or JsTokenKind.Identifier && Length == text.Length && string.CompareOrdinal(source, Start, text, 0, Length) == 0;
}
