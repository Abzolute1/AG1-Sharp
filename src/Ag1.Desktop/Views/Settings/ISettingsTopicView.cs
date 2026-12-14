using Microsoft.UI.Xaml;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One topic's view in Settings' content column: made the first time its page is shown, attached to the window's state once, shown and
/// left as the owner moves between topics. Its lead, sections and states are its own; the frame draws the title and its rule.
/// </summary>
internal interface ISettingsTopicView
{
    /// <summary>The view itself, put under the title.</summary>
    FrameworkElement View { get; }

    /// <summary>The buttons beside the title ("Add a model file…", "Download a model"); null for none.</summary>
    UIElement? TitleActions { get; }

    /// <summary>Whether it shows what the Host holds, so that a window not connected shows the offline state instead.</summary>
    bool NeedsHost { get; }

    /// <summary>Attaches the window's state, once, before it is first shown.</summary>
    void Attach(ShellContext context);

    /// <summary>Shows the topic <paramref name="page"/> names, reading what it shows again.</summary>
    Task ShowAsync(string page);

    /// <summary>The topic was left: any key typed in it is let go of, anything open in place is closed.</summary>
    void Left();
}
