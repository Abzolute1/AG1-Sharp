using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The surface of a filled control's template (the depth research, 2.6 and 2.7): a panel whose background fades between its states'
/// fills over Motion's fast step, so a hover eases in and a press eases out, and changes at once when Windows' animation effects are
/// off. Unlike <see cref="HoverLayer"/>, it is the control's own surface and takes the pointer.
/// </summary>
internal sealed class FadeSurface : Grid
{
    public FadeSurface()
    {
        Motion.FadeBackground(this);
    }
}
