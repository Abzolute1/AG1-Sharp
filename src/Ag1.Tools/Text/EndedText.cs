using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// A text with its line endings set aside (audit T7): every carriage return and line feed is a line feed in
/// <see cref="Text"/>, and which line feeds stood for both is remembered, so the text can be changed in that form and
/// given back with every line's own ending. A carriage return without a line feed after it is an ordinary character.
/// </summary>
public sealed class EndedText
{
    private List<bool> _windows;

    private EndedText(string text, List<bool> windows)
    {
        Text = text;
        _windows = windows;
    }

    /// <summary>The text with every line ending a line feed.</summary>
    public string Text { get; private set; }

    /// <summary>Takes the line endings out of <paramref name="text"/>.</summary>
    public static EndedText Parse(string text)
    {
        var windows = new List<bool>();
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                windows.Add(index > 0 && text[index - 1] == '\r');
            }
        }

        return new EndedText(Normalize(text), windows);
    }

    /// <summary><paramref name="text"/> with each carriage return and line feed made a line feed.</summary>
    public static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// Replaces every occurrence of <paramref name="oldText"/> in <see cref="Text"/>, from the left and without overlap,
    /// with <paramref name="newText"/>; both have line feeds for endings. The lines around keep their endings. When the new
    /// text has as many line breaks as the old, each takes the ending of the one it replaces, line by line; otherwise all
    /// take the ending most of the replaced ones had (the first of them on a tie), or, when the old text held no line
    /// break, the ending of the line it stood in. Only a text without any line break takes the new text's own endings,
    /// <paramref name="newTextWindows"/> telling whether they were a carriage return and a line feed.
    /// </summary>
    public void Replace(string oldText, string newText, bool newTextWindows)
    {
        var result = new StringBuilder(Text.Length);
        var windows = new List<bool>(_windows.Count);
        int removedPerMatch = Count(oldText);
        int addedPerMatch = Count(newText);
        int at = 0;
        int ending = 0;
        for (int found = Text.IndexOf(oldText, StringComparison.Ordinal); found >= 0; found = Text.IndexOf(oldText, found + oldText.Length, StringComparison.Ordinal))
        {
            ending = Copy(result, windows, at, found, ending);
            windows.AddRange(removedPerMatch == addedPerMatch
                ? _windows.GetRange(ending, removedPerMatch)
                : Enumerable.Repeat(Style(ending, removedPerMatch, newTextWindows), addedPerMatch));
            ending += removedPerMatch;
            result.Append(newText);
            at = found + oldText.Length;
        }

        _ = Copy(result, windows, at, Text.Length, ending);
        Text = result.ToString();
        _windows = windows;
    }

    /// <summary>The text with every line's own ending back.</summary>
    public string Render()
    {
        var result = new StringBuilder(Text.Length + _windows.Count(static windows => windows));
        int ending = 0;
        foreach (char c in Text)
        {
            if (c == '\n' && _windows[ending++])
            {
                result.Append('\r');
            }

            result.Append(c);
        }

        return result.ToString();
    }

    private static int Count(string text) => text.Count(static c => c == '\n');

    /// <summary>Copies <see cref="Text"/> from <paramref name="start"/> to <paramref name="end"/> with its endings; returns the index of the next ending.</summary>
    private int Copy(StringBuilder result, List<bool> windows, int start, int end, int ending)
    {
        result.Append(Text, start, end - start);
        int count = Count(Text[start..end]);
        windows.AddRange(_windows.GetRange(ending, count));
        return ending + count;
    }

    private bool Style(int ending, int removed, bool newTextWindows)
    {
        if (removed > 0)
        {
            int windows = _windows.GetRange(ending, removed).Count(static windows => windows);
            return windows * 2 == removed ? _windows[ending] : windows * 2 > removed;
        }

        return ending < _windows.Count ? _windows[ending] : ending > 0 ? _windows[ending - 1] : newTextWindows;
    }
}
