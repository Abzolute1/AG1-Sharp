using System.Runtime.InteropServices;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Ag1.Desktop.Views;

/// <summary>A photo picked, pasted or dropped before there is a conversation. Only Send opens the chat.</summary>
internal sealed partial class ChatStartView
{
    internal bool ReadingPicture { get; private set; }

    private void WirePictures()
    {
        ImagesButton.Click += (_, _) =>
        {
            if (Images.Editor is { } editor)
            {
                editor.Open();
            }
            else
            {
                Faults.Run(() => ChoosePictureAsync(null));
            }
        };
        RemovePicture.Click += (_, _) =>
        {
            if (_start is { IsSending: false } start)
            {
                start.Picture = null;
                start.SetFolderNotice(null);
                FocusBox();
            }
        };
        Box.Paste += (_, args) =>
        {
            if (Images.Editor is null && Clipboard.GetContent() is { } data && ComposerImages.Attaches(data))
            {
                args.Handled = true;
                Faults.Run(() => ChoosePictureAsync(data));
            }
        };
        Card.DragOver += (_, args) =>
        {
            if (Images.Editor is null && ComposerImages.Attaches(args.DataView))
            {
                args.Handled = true;
                args.AcceptedOperation = ImagesButton.IsEnabled ? DataPackageOperation.Copy : DataPackageOperation.None;
                args.DragUIOverride.Caption = "Attach an image";
                args.DragUIOverride.IsGlyphVisible = false;
            }
        };
        Card.Drop += (_, args) =>
        {
            if (Images.Editor is null && ComposerImages.Attaches(args.DataView))
            {
                args.Handled = true;
                var hold = args.GetDeferral();
                DataPackageView data = args.DataView;
                Faults.Run(async () =>
                {
                    try
                    {
                        await ChoosePictureAsync(data).ConfigureAwait(true);
                    }
                    finally
                    {
                        hold.Complete();
                    }
                });
            }
        };
    }

    private async Task ChoosePictureAsync(DataPackageView? data)
    {
        if (_start is not { IsShown: true, IsSending: false } start || ReadingPicture)
        {
            return;
        }

        ReadingPicture = true;
        Settle();
        try
        {
            IReadOnlyList<string> paths;
            if (data is null)
            {
                if (await EditorFiles.PickAsync(Box.XamlRoot).ConfigureAwait(true) is not { } file)
                {
                    return;
                }

                paths = [file.Path];
            }
            else
            {
                paths = await ComposerImages.PathsAsync(data, TimeProvider.System).ConfigureAwait(true);
            }

            if (paths.Count != 1 || await AttachFiles.ReadAsync(paths).ConfigureAwait(true) is not [{ IsImage: true, Bytes: > 0 and <= ImageLimits.MaxSourceBytes } picture])
            {
                start.SetFolderNotice("Choose one PNG, JPEG, WebP or BMP picture up to 20 MB.");
                return;
            }

            if (start.IsShown && !start.IsSending && Images.Editor is null)
            {
                start.Picture = picture.Path;
                start.SetFolderNotice(null);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or ArgumentException or NotSupportedException)
        {
            start.SetFolderNotice("AG1 couldn’t open that picture. Choose a file saved on this PC.");
        }
        finally
        {
            ReadingPicture = false;
            Settle();
            if (start.IsShown)
            {
                FocusBox();
            }
        }
    }

    private void ShowPicture(string? path)
    {
        if (string.Equals(PictureThumb.Tag as string, path, StringComparison.Ordinal))
        {
            return;
        }

        PictureThumb.Tag = path;
        PictureThumb.Source = null;
        PictureName.Text = path is null ? string.Empty : Path.GetFileName(path);
        PictureRow.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
        if (path is not null)
        {
            var file = new AttachedFile(PictureName.Text, path, path) { IsImage = true };
            Faults.Run(async () =>
            {
                var image = new Image();
                await ComposerImages.ThumbnailAsync(image, file).ConfigureAwait(true);
                if (string.Equals(PictureThumb.Tag as string, path, StringComparison.Ordinal))
                {
                    PictureThumb.Source = image.Source;
                }
            });
        }
    }
}
