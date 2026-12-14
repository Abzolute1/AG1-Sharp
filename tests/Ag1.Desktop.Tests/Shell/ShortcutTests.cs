using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The window's keyboard (v11, stage C): one coherent set with no two shortcuts on the same keys, each said the same way wherever it
/// is shown, and none that takes a key a text field would use: nothing while an input method composes, and Ctrl+Up and Ctrl+Down
/// stay the caret's in a field with text.
/// </summary>
public sealed class ShortcutTests
{
    [Fact]
    public void The_set_is_the_one_asked_for_and_no_two_shortcuts_share_keys()
    {
        Assert.Equal(
            ["palette:Ctrl+K", "new-session:Ctrl+N", "focus-composer:Ctrl+L", "previous-session:Ctrl+↑", "next-session:Ctrl+↓", "back:Alt+←", "forward:Alt+→", "sidebar:Ctrl+B", "panel:Ctrl+J", "preview:Ctrl+Shift+P", "preview-wide:Ctrl+Shift+E", "settings:Ctrl+,", "regions:F6", "close:Esc", "panel-alias:Ctrl+D"],
            Shortcuts.All.Select(static shortcut => shortcut.Id + ":" + shortcut.Gesture),
            StringComparer.Ordinal);
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(static shortcut => (shortcut.Key, shortcut.Control, shortcut.Alt, shortcut.Shift)).Distinct().Count());
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(static shortcut => shortcut.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(Shortcuts.Listed, static shortcut => string.Equals(shortcut.Id, Shortcuts.PanelAlias, StringComparison.Ordinal));
        Assert.Equal(Shortcuts.All.Count - 1, Shortcuts.Listed.Count);
    }

    [Fact]
    public void A_shortcut_is_written_as_the_sidebar_writes_it_as_a_tooltip_writes_it_and_as_a_screen_reader_says_it()
    {
        Shortcut palette = Shortcuts.Of(Shortcuts.Palette);
        Shortcut settings = Shortcuts.Of(Shortcuts.Settings);
        Shortcut next = Shortcuts.Of(Shortcuts.NextSession);

        Assert.Equal(("Ctrl K", "Ctrl+K", "Control plus K"), (palette.Keys, palette.Gesture, palette.Spoken));
        Assert.Equal(("Ctrl ,", "Control plus comma"), (settings.Keys, settings.Spoken));
        Assert.Equal("Control plus Down arrow", next.Spoken);
        Assert.Equal("Alt plus Left arrow", Shortcuts.Of(Shortcuts.Back).Spoken);
        Assert.Throws<KeyNotFoundException>(() => Shortcuts.Of("rename"));
    }

    [Fact]
    public void Nothing_fires_while_an_input_method_composes_and_the_caret_keeps_ctrl_up_and_down_in_a_field_with_text()
    {
        var composing = new FocusFacts(InTextField: true, HasText: true, Composing: true);
        var withText = new FocusFacts(InTextField: true, HasText: true, Composing: false);
        var empty = new FocusFacts(InTextField: true, HasText: false, Composing: false);

        Assert.All(Shortcuts.All, shortcut => Assert.False(Shortcuts.Fires(shortcut.Id, composing), shortcut.Id));
        Assert.All(Shortcuts.All, shortcut => Assert.True(Shortcuts.Fires(shortcut.Id, FocusFacts.Elsewhere), shortcut.Id));
        Assert.False(Shortcuts.Fires(Shortcuts.PreviousSession, withText));
        Assert.False(Shortcuts.Fires(Shortcuts.NextSession, withText));
        Assert.True(Shortcuts.Fires(Shortcuts.NextSession, empty));
        Assert.True(Shortcuts.Fires(Shortcuts.Palette, withText));
        Assert.True(Shortcuts.Fires(Shortcuts.NewSession, withText));
        Assert.True(Shortcuts.Fires(Shortcuts.Back, withText));
    }
}
