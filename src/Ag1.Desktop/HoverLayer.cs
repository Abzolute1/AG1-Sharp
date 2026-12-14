using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The faint overlay a control's template lays over its own surface on hover and press (v11, Buttons.xaml and Choices.xaml):
/// a panel whose background fades between the states' brushes, through <see cref="Motion"/>, so that nothing fades when
/// Windows' animation effects are off. It is a control of the app's own in the templates' markup, which the window's type
/// provider resolves.
/// </summary>
internal sealed class HoverLayer : Grid
{
    public HoverLayer()
    {
        IsHitTestVisible = false;
        Motion.FadeBackground(this);
    }
}
