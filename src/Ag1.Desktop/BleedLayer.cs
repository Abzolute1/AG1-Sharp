using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>
/// The hover fill of a right-panel row (the depth research, 2.6: a row's hover "bleeds 8 px past the column"): a <see cref="HoverLayer"/>
/// that reaches 8 px past its row's words on each side, so the words stay on the panel's column while the fill frames them. Set in code
/// because the theme's scales hold no negative measure.
/// </summary>
internal sealed class BleedLayer : Microsoft.UI.Xaml.Controls.Grid
{
    public BleedLayer()
    {
        IsHitTestVisible = false;
        Margin = new Thickness(-8, 0, -8, 0);
        CornerRadius = new CornerRadius(6);
        Motion.FadeBackground(this);
    }
}
