using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>Image-only choices in the ordinary model menu. A session change invalidates a pending selection.</summary>
internal sealed class ImageModelMenu(ShellViewModel shell, MenuSheet sheet, Views.ImageComposer images, DisplayPreferences preferences, Func<string> sessionKey, Action<bool> select)
{
    public void Append(StackPanel page, string target, bool noChatModel)
    {
        if (shell.SelectedSession is { IsClosed: true })
        {
            return;
        }

        void Add(bool cloud)
        {
            string name = cloud ? "OpenAI Image" : "Local image";
            var row = MenuRow.Choice(name, cloud ? "API charges apply" : "On this PC", images.Editor?.Cloud == cloud,
                string.Empty, cloud ? "composer.model.openai-image" : "composer.model.images", name);
            row.IsEnabled = images.Editor?.CanSwitch != false && shell.ModelsPage?.CanChoose != false && shell.Conversation is not { IsRunning: true };
            row.Run = () => sheet.Close(() =>
            {
                if (string.Equals(target, sessionKey(), StringComparison.Ordinal) && (!cloud || preferences.Images.Cloud))
                {
                    select(cloud);
                }
            });
            page.Children.Add(row);
        }

        Add(cloud: false);
        if (preferences.Images.Cloud)
        {
            Add(cloud: true);
        }

        if (images.Editor is { } image && noChatModel)
        {
            MenuRow back = MenuRow.Action("Back to chat", "composer.model.chat");
            back.IsEnabled = image.CanSwitch;
            back.Run = () => sheet.Close(() =>
            {
                if (string.Equals(target, sessionKey(), StringComparison.Ordinal) && ReferenceEquals(image, images.Editor))
                {
                    Faults.Run(image.BackToChatAsync);
                }
            });
            page.Children.Add(back);
        }
    }
}
