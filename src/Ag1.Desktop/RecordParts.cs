using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>The parts of the session record in the window's markup (C33).</summary>
internal sealed record RecordParts(SelectorBar Tabs, IReadOnlyList<(string Tag, FrameworkElement View)> Views, FrameworkElement LaterTab, Button Back);
