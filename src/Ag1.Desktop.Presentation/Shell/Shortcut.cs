namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One of the window's keyboard shortcuts (v11, stage C): what it does and its keys, as tooltips, the palette's right column and
/// Settings show them. The window maps <see cref="Key"/> to the platform's key; nothing here knows the UI framework.
/// </summary>
/// <param name="Id">The shortcut's id, which the window and the palette's commands name.</param>
/// <param name="Description">What it does, in a few words.</param>
/// <param name="Key">The key: a letter, <c>Comma</c>, <c>Period</c>, <c>Up</c>, <c>Down</c>, <c>Left</c>, <c>Right</c>, <c>Escape</c> or <c>F6</c>.</param>
/// <param name="Control">Whether Ctrl is held.</param>
/// <param name="Alt">Whether Alt is held.</param>
/// <param name="Shift">Whether Shift is held.</param>
public sealed record Shortcut(string Id, string Description, string Key, bool Control = false, bool Alt = false, bool Shift = false)
{
    /// <summary>The keys as the window shows them beside a command: <c>Ctrl K</c>, as the v11 sidebar writes them.</summary>
    public string Keys => string.Join(' ', Parts());

    /// <summary>The keys as a tooltip writes them: <c>Ctrl+K</c>.</summary>
    public string Gesture => string.Join('+', Parts());

    /// <summary>The keys as a screen reader says them.</summary>
    public string Spoken => string.Join(" plus ", Parts().Select(static part => part switch
    {
        "Ctrl" => "Control",
        "," => "comma",
        "." => "period",
        "↑" => "Up arrow",
        "↓" => "Down arrow",
        "←" => "Left arrow",
        "→" => "Right arrow",
        "Esc" => "Escape",
        _ => part,
    }));

    private IEnumerable<string> Parts()
    {
        if (Control)
        {
            yield return "Ctrl";
        }

        if (Alt)
        {
            yield return "Alt";
        }

        if (Shift)
        {
            yield return "Shift";
        }

        yield return Key switch
        {
            "Comma" => ",",
            "Period" => ".",
            "Up" => "↑",
            "Down" => "↓",
            "Left" => "←",
            "Right" => "→",
            "Escape" => "Esc",
            _ => Key,
        };
    }
}
