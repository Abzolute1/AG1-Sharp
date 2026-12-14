using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The parts of the chips under the composer in the window's markup (v11, stage D): each chip, its words and its menu, and the model
/// chip's muted level; the menus open above the card, clear of it. The message box itself, for the <c>/</c> menu (skills of 2026-12-10).
/// </summary>
internal sealed record ComposerParts(Button AccessButton, TextBlock AccessLabel, Button ModelButton, TextBlock ModelLabel, TextBlock ModelEffort, Microsoft.UI.Xaml.FrameworkElement Card, TextBox Input);
