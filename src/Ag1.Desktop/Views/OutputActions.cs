using System.Runtime.InteropServices;
using System.Text;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Views.Transcript;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Ag1.Desktop.Views;

/// <summary>
/// What a row of the session panel's Outputs does (row D-P8-118). A file opens in the preview pane, the Host deciding it is one of the
/// session's inside its folder; a kept picture or an answer's drawing opens larger as a picture in the transcript does. Its menu shows a
/// file in its folder or copies its path, and copies or saves a picture. A path comes from a model's work: it is only ever shown as text,
/// and a file is shown in Explorer only when it lies inside the session's folder and is there now; nothing is run.
/// </summary>
internal static class OutputActions
{
    private const string Gone = "This file is no longer in the chat's folder.";
    private const string Unreadable = "This picture can no longer be read.";

    /// <summary>Opens what <paramref name="row"/> names.</summary>
    public static async Task OpenAsync(OutputRow row, OutputList outputs, XamlRoot? root)
    {
        if (row.IsFile)
        {
            // SessionPanel follows the actual preview visibility and size.
            // The asynchronous open can finish before layout, or after a
            // quick close. Dismissing overlays here loses the user's choice.
            _ = await outputs.OpenAsync(row, CancellationToken.None).ConfigureAwait(true);
            return;
        }

        if (await PictureOfAsync(row, outputs).ConfigureAwait(true) is not { } picture)
        {
            outputs.Say(Unreadable);
            return;
        }

        outputs.Say(string.Empty);
        await Pictures.OpenAsync(picture, root).ConfigureAwait(true);
    }

    /// <summary>The menu of <paramref name="row"/>: a file's Show in folder and Copy path; a picture's Copy and Save as; each with Open first.</summary>
    public static MenuFlyout Menu(OutputRow row, OutputList outputs, FrameworkElement anchor, string? workspace, Action? review)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item(row.IsFile ? "Open in preview" : "Open larger", "details.outputs.menu.open", () => OpenAsync(row, outputs, anchor.XamlRoot)));
        if (row.IsFile)
        {
            if (review is not null)
            {
                menu.Items.Add(Item("Review change in chat", "details.outputs.menu.change", () =>
                {
                    review();
                    return Task.CompletedTask;
                }));
            }

            menu.Items.Add(Item("Show in folder", "details.outputs.menu.folder", () => ShowInFolderAsync(row, outputs, workspace)));
            menu.Items.Add(Item("Copy path", "details.outputs.menu.path", () =>
            {
                if (FullPath(workspace, row.Body.Path) is { } full)
                {
                    CopyPath(full);
                }

                return Task.CompletedTask;
            }));
            return menu;
        }

        if (row.IsPicture)
        {
            menu.Items.Add(Item("Copy image", "details.outputs.menu.copy", async () =>
            {
                if (await PictureOfAsync(row, outputs).ConfigureAwait(true) is not { } picture || !await Pictures.CopyAsync(picture).ConfigureAwait(true))
                {
                    outputs.Say(Unreadable);
                }
            }));
        }

        menu.Items.Add(Item("Save image as…", "details.outputs.menu.save", async () =>
        {
            if (await PictureOfAsync(row, outputs).ConfigureAwait(true) is { } picture)
            {
                await Pictures.SaveAsync(picture, anchor.XamlRoot).ConfigureAwait(true);
            }
            else
            {
                outputs.Say(Unreadable);
            }
        }));
        return menu;
    }

    public static MenuFlyout Folder(string path)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Open in File Explorer", "details.folder.open", () => SessionActions.OpenFolderAsync(path)));
        menu.Items.Add(Item("Copy folder path", "details.folder.copy", () =>
        {
            CopyPath(path);
            return Task.CompletedTask;
        }));
        return menu;
    }

    private static void CopyPath(string path)
    {
        var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        data.SetText(path);
        Clipboard.SetContent(data);
    }

    private static string? FullPath(string? workspace, string? path) => OutputRow.FullPathIn(workspace, path);

    /// <summary>A kept picture as the transcript has it, or an answer's drawing read as its SVG text; null when it cannot be read now.</summary>
    private static async Task<Picture?> PictureOfAsync(OutputRow row, OutputList outputs)
    {
        if (row.IsPicture)
        {
            return row.ImageWith(outputs.Images) is { } image ? Picture.Of(image) : null;
        }

        string? svg;
        try
        {
            svg = row.ImageWith(outputs.Images) is { } kept
                ? await kept.ReadAsync(1, withFile: true, CancellationToken.None).ConfigureAwait(true) is { File: { } file } ? Encoding.UTF8.GetString(Convert.FromBase64String(file)) : null
                : await outputs.DrawingAsync(row, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception unread) when (unread is Contracts.Ipc.HostCallException or IOException or ObjectDisposedException or FormatException)
        {
            svg = null;
        }

        return svg is null ? null : SvgFigure.PictureOf(svg, row.Name);
    }

    /// <summary>Shows the file selected in its folder in File Explorer, only when it lies inside the session's folder and is there now.</summary>
    private static async Task ShowInFolderAsync(OutputRow row, OutputList outputs, string? workspace)
    {
        if (FullPath(workspace, row.Body.Path) is not { } full || !File.Exists(full))
        {
            outputs.Say(Gone);
            return;
        }

        try
        {
            var options = new Windows.System.FolderLauncherOptions();
            options.ItemsToSelect.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(full));
            _ = await Windows.System.Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(full)!, options);
            outputs.Say(string.Empty);
        }
        catch (Exception refused) when (refused is COMException or UnauthorizedAccessException or ArgumentException or FileNotFoundException)
        {
            Faults.Record(refused, "launcher");
            outputs.Say(Gone);
        }
    }

    private static MenuFlyoutItem Item(string text, string id, Func<Task> run)
    {
        var item = new MenuFlyoutItem { Text = text };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, id);
        item.Click += (_, _) => Faults.Run(run);
        return item;
    }
}
