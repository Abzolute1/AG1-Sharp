using Ag1.Contracts.Ipc;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Ag1.Desktop.Views;

/// <summary>Only an explicit open, save or attach action touches a file. The provider never gets its name or path.</summary>
internal static class EditorFiles
{
    public static async Task<ImageCanvasBody?> OpenAsync(XamlRoot root, Presentation.Conversation.ImageEditorClient client, CancellationToken cancellationToken)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (string type in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" })
        {
            picker.FileTypeFilter.Add(type);
        }

        Initialize(picker, root);
        if (await picker.PickSingleFileAsync() is not { } file)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using Stream source = await file.OpenStreamForReadAsync().ConfigureAwait(true);
        if (source.Length is <= 0 or > ImageStudio.MaxFileBytes)
        {
            throw new IOException("Choose a still image up to 8 MB.");
        }

        byte[] bytes = new byte[checked((int)source.Length)];
        await source.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(true);
        return await client.OpenAsync(bytes, cancellationToken).ConfigureAwait(true);
    }

    public static async Task<bool> SaveAsync(XamlRoot root, ImageCanvasBody image, CancellationToken cancellationToken)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = "AG1 image",
            CommitButtonText = "Save",
        };
        picker.FileTypeChoices.Add("PNG image", [".png"]);
        Initialize(picker, root);
        if (await picker.PickSaveFileAsync() is not { } file)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await FileIO.WriteBytesAsync(file, image.Png.ToArray());
        return true;
    }

    private static void Initialize(object picker, XamlRoot root)
    {
        if (root.ContentIslandEnvironment is not { } island)
        {
            throw new IOException("The window is no longer available.");
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, Microsoft.UI.Win32Interop.GetWindowFromWindowId(island.AppWindowId));
    }
}
