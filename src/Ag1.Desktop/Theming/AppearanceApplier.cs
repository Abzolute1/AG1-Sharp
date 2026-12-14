using System.ComponentModel;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Views.Transcript;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Theming;

/// <summary>
/// Applies Settings → Appearance to the window as the owner changes it (2026-12-03): the interface size at the root, the conversation's
/// and code's type in the transcript (<see cref="ReadingType"/>), the width of the conversation and of the message box, and less motion.
/// The fonts and the density reach the styles at the next start (<see cref="AppearanceStart"/>); what is drawn in code takes them at once.
/// </summary>
internal sealed class AppearanceApplier
{
    /// <summary>The conversation column's padding either side: its reading width is the column's less these.</summary>
    private const double ColumnPadding = 64;

    private readonly DisplayPreferences _preferences;
    private readonly ScaleHost _scaler;
    private readonly FrameworkElement _conversation;
    private readonly FrameworkElement _composer;
    private readonly FrameworkElement _root;

    public AppearanceApplier(DisplayPreferences preferences, ScaleHost scaler, FrameworkElement conversation, FrameworkElement composer, FrameworkElement root)
    {
        _preferences = preferences;
        _scaler = scaler;
        _conversation = conversation;
        _composer = composer;
        _root = root;
        preferences.PropertyChanged += OnChanged;
        Apply();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(DisplayPreferences.Appearance), StringComparison.Ordinal))
        {
            Apply();
        }
    }

    private void Apply()
    {
        Appearance appearance = _preferences.Appearance;
        LiveAppearance.Set(appearance);
        _scaler.Factor = appearance.ScaleFactor;
        double width = appearance.ColumnWidth;
        _conversation.MaxWidth = double.IsInfinity(width) ? double.PositiveInfinity : width + ColumnPadding;
        _composer.MaxWidth = width;
        ReadingType.Refresh(_root);
    }
}
