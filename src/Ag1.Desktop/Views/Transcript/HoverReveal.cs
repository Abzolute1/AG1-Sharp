using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// Shows a block's actions while the pointer is over the block or the keyboard is in it (v11 stage B): at rest they are there,
/// in the tab order and to UI Automation, but not drawn, so nothing sits under every message and nothing moves when they show.
/// </summary>
internal static class HoverReveal
{
    /// <summary>Reveals <paramref name="actions"/> while the pointer is over <paramref name="area"/> or focus is within it.</summary>
    public static void Attach(UIElement area, UIElement actions)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(actions);
        bool over = false;
        bool focused = false;
        void Show() => actions.Opacity = over || focused ? 1 : 0;
        actions.Opacity = 0;
        area.PointerEntered += (_, _) =>
        {
            over = true;
            Show();
        };
        area.PointerExited += (_, _) =>
        {
            over = false;
            Show();
        };
        area.PointerCanceled += (_, _) =>
        {
            over = false;
            Show();
        };
        area.GotFocus += (_, args) =>
        {
            focused = args.OriginalSource is UIElement { FocusState: FocusState.Keyboard } or UIElement { FocusState: FocusState.Programmatic };
            Show();
        };
        area.LostFocus += (_, _) =>
        {
            focused = false;
            Show();
        };
    }
}
