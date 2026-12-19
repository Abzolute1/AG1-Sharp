using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>The parts of the session panel in the window's views (C33): the panel, the top bar's toggle, the handle, the session's view, and the changes.</summary>
internal sealed record PanelParts(FrameworkElement Pane, Button Toggle, ResizeGrip Grip, FrameworkElement View, FrameworkElement Preview, FrameworkElement ChangesSection, ItemsControl ChangesList);
