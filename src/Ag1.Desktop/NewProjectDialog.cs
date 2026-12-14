using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// New project (plan revision 150): the app's dialog, with a name and the two ways to make the project. Create makes
/// <c>&lt;projects folder&gt;\&lt;name&gt;</c>, whose full path the dialog shows as the name is typed; "Use a folder on this PC…" closes it
/// for Windows' folder picker. A name that cannot be a folder's, a folder already there with files in it, and a folder that cannot be
/// made each get one plain sentence under the field, and Create waits; nothing is overwritten or deleted. The file system is read and
/// written off the window's thread.
/// </summary>
internal static class NewProjectDialog
{
    /// <summary>
    /// Shows the dialog; the project's folder once it is made, or <c>Pick</c> when the user chose to use a folder on this PC instead, or
    /// neither when they cancelled.
    /// </summary>
    public static async Task<(string? Folder, bool Pick)> ShowAsync(XamlRoot root, string parent, BroadPlaces places)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(places);
        var name = new TextBox { Header = "Name", PlaceholderText = "my-game", MaxLength = ProjectFolders.LongestName + 20 };
        AutomationProperties.SetAutomationId(name, "newproject.name");
        AutomationProperties.SetName(name, "Name of the project");
        var problem = new TextBlock { Style = Style("Ag1TextUi"), Foreground = Brush("Ag1ForegroundBrush"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(problem, "newproject.problem");
        AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var where = new TextBlock { Style = Style("Ag1TextCaption"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(where, "newproject.path");
        var content = new StackPanel { Spacing = 8, Width = 420 };
        content.Children.Add(name);
        content.Children.Add(problem);
        content.Children.Add(where);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            Title = "New project",
            Content = content,
            PrimaryButtonText = "Create",
            SecondaryButtonText = "Use a folder on this PC…",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        int asked = 0;
        string target = string.Empty;
        async Task CheckAsync()
        {
            int mine = ++asked;
            string typed = name.Text;
            target = ProjectFolders.NameProblem(typed) is null ? ProjectFolders.Target(parent, typed) : string.Empty;
            where.Text = target.Length > 0 ? "Makes the folder " + target : "Makes a folder in " + parent;
            string? said = ProjectFolders.NameProblem(typed) is { } bad && typed.Trim().Length > 0 ? bad : null;
            if (said is null && target.Length > 0)
            {
                string folder = target;
                said = await Task.Run(() => ProjectFolders.TargetProblem(folder) ?? Refused(folder, places)).ConfigureAwait(true);
            }

            if (mine == asked)
            {
                Show(problem, said);
                dialog.IsPrimaryButtonEnabled = said is null && target.Length > 0;
            }
        }

        name.TextChanged += (_, _) => Faults.Run(CheckAsync);
        dialog.PrimaryButtonClick += (_, args) =>
        {
            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            string folder = target;
            Faults.Run(async () =>
            {
                try
                {
                    string? said = folder.Length == 0 ? "Give the project a name." : await Task.Run(() => ProjectFolders.Make(folder)).ConfigureAwait(true);
                    args.Cancel = said is not null;
                    Show(problem, said);
                }
                finally
                {
                    deferral.Complete();
                }
            });
        };
        where.Text = "Makes a folder in " + parent;
        ContentDialogResult result = await dialog.ShowAsync();
        return result switch
        {
            ContentDialogResult.Primary => (target, false),
            ContentDialogResult.Secondary => (null, true),
            _ => (null, false),
        };
    }

    /// <summary>The sentence of a folder the Host would refuse as a workspace, so that it is never made; null otherwise.</summary>
    private static string? Refused(string folder, BroadPlaces places) =>
        BroadFolders.Judge(folder, places) is (FolderVerdict.Refused, string words) ? words : null;

    private static void Show(TextBlock problem, string? said)
    {
        problem.Text = said ?? string.Empty;
        problem.Visibility = said is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Microsoft.UI.Xaml.Media.Brush Brush(string key) => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];
}
