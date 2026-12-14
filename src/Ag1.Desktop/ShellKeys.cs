using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Ag1.Desktop;

/// <summary>
/// The window's keyboard shortcuts (v11, stage C): <see cref="Shortcuts.All"/>, each an accelerator of the window's root that asks
/// <see cref="Shortcuts.Fires"/> before it acts. A shortcut that may not act leaves the key to the focused control, as if there
/// were none: nothing fires while an input method composes text, and Ctrl+Up and Ctrl+Down move the caret in a field with text.
/// The accelerators' tooltips are hidden; the keys are said in each control's own tooltip, the palette and Settings.
/// </summary>
internal sealed class ShellKeys
{
    private readonly UIElement _root;
    private readonly HashSet<TextBox> _watched = [];
    private readonly HashSet<TextBox> _composing = [];

    private ShellKeys(UIElement root) => _root = root;

    /// <summary>Gives <paramref name="root"/> the shortcuts, each running its action of <paramref name="actions"/> by its id.</summary>
    public static void Attach(UIElement root, IReadOnlyDictionary<string, Action> actions)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(actions);
        var keys = new ShellKeys(root);

        // The window's accelerators are not shown as a tooltip over everything it holds (the owner saw "F6" wherever they pointed).
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        root.GotFocus += (_, args) => keys.Watch(args.OriginalSource as TextBox);
        foreach (Shortcut shortcut in Shortcuts.All)
        {
            if (actions.TryGetValue(shortcut.Id, out Action? action))
            {
                foreach (KeyboardAccelerator accelerator in Accelerators(shortcut))
                {
                    string id = shortcut.Id;
                    accelerator.Invoked += (_, args) =>
                    {
                        if (Shortcuts.Fires(id, keys.Facts()))
                        {
                            action();
                            args.Handled = true;
                        }
                    };
                    root.KeyboardAccelerators.Add(accelerator);
                }
            }
        }
    }

    /// <summary>The key of <paramref name="name"/> as the platform names it.</summary>
    public static VirtualKey KeyOf(string name) => name switch
    {
        "Comma" => (VirtualKey)188,
        "Period" => (VirtualKey)190,
        "Up" => VirtualKey.Up,
        "Down" => VirtualKey.Down,
        "Left" => VirtualKey.Left,
        "Right" => VirtualKey.Right,
        "Escape" => VirtualKey.Escape,
        "F6" => VirtualKey.F6,
        _ when name.Length == 1 && char.IsAsciiLetterUpper(name[0]) => VirtualKey.A + (name[0] - 'A'),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "A shortcut's key is a capital letter or one of the named keys."),
    };

    /// <summary>The accelerators of a shortcut: F6 also takes Shift, to go back the other way.</summary>
    private static IEnumerable<KeyboardAccelerator> Accelerators(Shortcut shortcut)
    {
        VirtualKeyModifiers modifiers = (shortcut.Control ? VirtualKeyModifiers.Control : VirtualKeyModifiers.None)
            | (shortcut.Alt ? VirtualKeyModifiers.Menu : VirtualKeyModifiers.None)
            | (shortcut.Shift ? VirtualKeyModifiers.Shift : VirtualKeyModifiers.None);
        yield return new KeyboardAccelerator { Key = KeyOf(shortcut.Key), Modifiers = modifiers };
        if (string.Equals(shortcut.Id, Shortcuts.Regions, StringComparison.Ordinal))
        {
            yield return new KeyboardAccelerator { Key = KeyOf(shortcut.Key), Modifiers = VirtualKeyModifiers.Shift };
        }
    }

    /// <summary>A text field that takes the focus is watched for an input method's composition, once.</summary>
    private void Watch(TextBox? box)
    {
        if (box is null || !_watched.Add(box))
        {
            return;
        }

        box.TextCompositionStarted += (_, _) => _composing.Add(box);
        box.TextCompositionEnded += (_, _) => _composing.Remove(box);
        box.LostFocus += (_, _) => _composing.Remove(box);
    }

    /// <summary>Where the keyboard is now.</summary>
    private FocusFacts Facts() => FocusManager.GetFocusedElement(_root.XamlRoot) switch
    {
        TextBox box => new FocusFacts(InTextField: true, HasText: box.Text.Length > 0, Composing: _composing.Contains(box)),
        // A key's field is never read, not even for its length: it counts as holding text.
        PasswordBox or RichEditBox => new FocusFacts(InTextField: true, HasText: true, Composing: false),
        _ => FocusFacts.Elsewhere,
    };
}
