using System.Runtime.InteropServices;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Ag1.Desktop.Views;

/// <summary>A photo picked, pasted or dropped before there is a conversation. Only Send opens the chat.</summary>
internal sealed class ChatStartPictures(ChatStart start, TextBox input, ImageComposer images, Action settle, Action focus)
{
    internal bool ReadingPicture { get; private set; }

    internal void Wire(Border card, Button attach, Button remove)
    {
        images.Attach = ReturnAsync;
        attach.Click += (_, _) =>
        {
            if (images.Editor is { } editor)
            {
                editor.Open();
            }
            else
            {
                Faults.Run(() => ChoosePictureAsync(null));
            }
        };
        remove.Click += (_, _) =>
        {
            if (!start.IsSending)
            {
                start.Picture = null;
                start.SetFolderNotice(null);
                focus();
            }
        };
        input.Paste += (_, args) =>
        {
            if (images.Editor is null && ComposerImages.ClipboardContent() is { } data && ComposerImages.Attaches(data))
            {
                args.Handled = true;
                Faults.Run(() => ChoosePictureAsync(data));
            }
        };
        card.DragOver += (_, args) =>
        {
            if (images.Editor is null && ComposerImages.HasImage(args.DataView))
            {
                args.Handled = true;
                args.AcceptedOperation = attach.IsEnabled ? DataPackageOperation.Copy : DataPackageOperation.None;
                args.DragUIOverride.Caption = "Attach an image";
                args.DragUIOverride.IsGlyphVisible = false;
            }
        };
        card.Drop += (_, args) =>
        {
            if (images.Editor is null && ComposerImages.HasImage(args.DataView))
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

    private async Task<bool> ReturnAsync(Contracts.Ipc.ImageCanvasBody image, CancellationToken token)
    {
        if (start.Picture is not null || !start.IsShown || start.IsSending || images.Editor is not { } owner)
        {
            return false;
        }

        string path = await ComposerImages.StageAsync(image.Png, TimeProvider.System, token).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(owner, images.Editor) || start.Picture is not null || !start.IsShown || start.IsSending)
        {
            return false;
        }

        start.Picture = path;
        start.SetFolderNotice(null);
        return true;
    }

    internal async Task ChoosePictureAsync(DataPackageView? data)
    {
        if (!start.IsShown || start.IsSending || ReadingPicture || images.Editor is not null)
        {
            return;
        }

        ReadingPicture = true;
        settle();
        try
        {
            IReadOnlyList<string> paths;
            if (data is null)
            {
                if (await EditorFiles.PickAsync(input.XamlRoot).ConfigureAwait(true) is not { } file)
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
                start.Picture = null;
                start.SetFolderNotice("Choose one PNG, JPEG, WebP or BMP picture up to 20 MB.");
                return;
            }

            if (start.IsShown && !start.IsSending && images.Editor is null)
            {
                start.Picture = picture.Path;
                start.SetFolderNotice(null);
            }
        }
        catch (InvalidDataException)
        {
            start.Picture = null;
            start.SetFolderNotice("Choose one PNG, JPEG, WebP or BMP picture up to 20 MB.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or ArgumentException or NotSupportedException)
        {
            start.Picture = null;
            start.SetFolderNotice("AG1 couldn’t open that picture. Choose a file saved on this PC.");
        }
        finally
        {
            ReadingPicture = false;
            settle();
            if (start.IsShown)
            {
                focus();
            }
        }
    }
}
