using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One page of Settings made of several views, one under the other (the v13 boards' flat list folded the older second-level topics into
/// their pages): Local models with its Backends, Folders and tools with its toolchains and what each tier can reach. The first view's muted
/// line is the page's; the others' are left out, their groups' labels say what they are. Each view is attached, shown and left with the
/// page; the page needs the Host when any of them does.
/// </summary>
internal sealed class StackedTopicView : UserControl, ISettingsTopicView
{
    private readonly ISettingsTopicView[] _views;

    public StackedTopicView(params ISettingsTopicView[] views)
    {
        ArgumentNullException.ThrowIfNull(views);
        _views = views;
        var stack = new StackPanel();
        for (int index = 0; index < views.Length; index++)
        {
            FrameworkElement view = views[index].View;
            if (index > 0)
            {
                view.Loaded += (_, _) => _ = DropLead(view);
            }

            stack.Children.Add(view);
        }

        Content = stack;
    }

    /// <inheritdoc />
    public FrameworkElement View => this;

    /// <inheritdoc />
    public UIElement? TitleActions => _views.Select(static view => view.TitleActions).FirstOrDefault(static actions => actions is not null);

    /// <inheritdoc />
    public bool NeedsHost => _views.Any(static view => view.NeedsHost);

    /// <inheritdoc />
    public void Attach(ShellContext context)
    {
        foreach (ISettingsTopicView view in _views)
        {
            view.Attach(context);
        }
    }

    /// <inheritdoc />
    public Task ShowAsync(string page) => Task.WhenAll(_views.Select(view => view.ShowAsync(page)));

    /// <inheritdoc />
    public void Left()
    {
        foreach (ISettingsTopicView view in _views)
        {
            view.Left();
        }
    }

    /// <summary>Collapses the first muted line under a title in <paramref name="root"/>: the page has one already.</summary>
    private static bool DropLead(DependencyObject root)
    {
        Style lead = SettingsParts.Style("Ag1SettingsLead");
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is TextBlock text && ReferenceEquals(text.Style, lead))
            {
                text.Visibility = Visibility.Collapsed;
                return true;
            }

            if (DropLead(child))
            {
                return true;
            }
        }

        return false;
    }
}
