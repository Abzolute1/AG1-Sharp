using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>A topic this build does not have yet: said plainly, with nothing to press.</summary>
internal sealed class PendingTopicView : UserControl, ISettingsTopicView
{
    public PendingTopicView(string page)
    {
        string label = Presentation.Pages.SettingsSection.Of(page)?.Label ?? page;
        Content = new TextBlock
        {
            Text = label + " is not part of this build yet. Nothing here can be changed for now.",
            Style = (Style)Application.Current.Resources["Ag1SettingsLead"],
            TextWrapping = TextWrapping.Wrap,
        };
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
    }

    public Task ShowAsync(string page) => Task.CompletedTask;

    public void Left()
    {
    }
}
