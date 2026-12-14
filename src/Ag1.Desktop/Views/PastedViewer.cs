using Ag1.Desktop.Views.Transcript;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ag1.Desktop.Views;

/// <summary>
/// A long paste read before it is sent, or in the owner's message after (row D-P8-120): a quiet flyout anchored to its row, on the app's
/// menu surface, its name and size above the text in the code face, scrolling both ways; the text can be selected and copied, never
/// edited. Esc or a click elsewhere closes it.
/// </summary>
internal static class PastedViewer
{
    private const double Widest = 640;
    private const double Tallest = 420;

    private static Style? _presenter;

    /// <summary>Opens <paramref name="text"/>, named <paramref name="name"/>, at <paramref name="anchor"/>.</summary>
    public static void Open(FrameworkElement anchor, string name, string text)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(text);
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(12, 8, 12, 0) };
        heading.Children.Add(Ui.Text("Ag1TextUiMedium", name));
        heading.Children.Add(Ui.Text("Ag1TextMeta", Presentation.Conversation.PastedText.Size(text)));

        TextBlock body = Ui.Text("Ag1TextCodeSmall", text);
        body.IsTextSelectionEnabled = true;
        body.TextWrapping = TextWrapping.NoWrap;
        body.Padding = new Thickness(12, 0, 12, 12);
        Ui.Literal(body);
        AutomationProperties.SetAutomationId(body, "pasted.view.text");
        AutomationProperties.SetName(body, name);
        var scroll = new ScrollViewer
        {
            Content = body,
            MaxHeight = Tallest,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var panel = new StackPanel { Spacing = 8, MinWidth = 320, MaxWidth = Widest };
        panel.Children.Add(heading);
        panel.Children.Add(scroll);
        AutomationProperties.SetAutomationId(panel, "pasted.view");
        AutomationProperties.SetName(panel, name + ", " + Presentation.Conversation.PastedText.Size(text));
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.TopEdgeAlignedLeft, FlyoutPresenterStyle = Presenter() };
        flyout.ShowAt(anchor);
    }

    /// <summary>The app's menu surface, wide enough to read code in, its own scroller left to the text.</summary>
    private static Style Presenter()
    {
        if (_presenter is { } made)
        {
            return made;
        }

        made = new Style(typeof(FlyoutPresenter)) { BasedOn = Ui.Style("Ag1MenuPresenter") };
        made.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, Widest + 10));
        made.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        made.Setters.Add(new Setter(ScrollViewer.VerticalScrollModeProperty, ScrollMode.Disabled));
        made.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        _presenter = made;
        return made;
    }
}
