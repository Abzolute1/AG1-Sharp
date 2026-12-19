using Ag1.Contracts.Ipc;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Ag1.Desktop.Views;

/// <summary>Only an explicit open, save or attach action touches a file. The provider never gets its name or path.</summary>
internal static class EditorFiles
{
    internal static async Task<StorageFile?> PickAsync(XamlRoot root)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (string type in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" })
        {
            picker.FileTypeFilter.Add(type);
        }

        Initialize(picker, root);
        return await picker.PickSingleFileAsync();
    }

    public static async Task<ImageCanvasBody?> OpenAsync(XamlRoot root, Presentation.Conversation.ImageEditorClient client, CancellationToken cancellationToken)
    {
        if (await PickAsync(root).ConfigureAwait(true) is not { } file)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using Stream source = await file.OpenStreamForReadAsync().ConfigureAwait(true);
        return await PrepareAsync(source, client, cancellationToken).ConfigureAwait(true);
    }

    internal static async Task<ImageCanvasBody?> LoadAsync(string path, Presentation.Conversation.ImageEditorClient client, CancellationToken token)
    {
        using Stream source = File.OpenRead(path);
        return await PrepareAsync(source, client, token).ConfigureAwait(true);
    }

    /// <summary>A paste or drop for an image model goes directly to the local canvas. It never becomes a message attachment.</summary>
    internal static async Task<ImageCanvasBody?> ImportAsync(DataPackageView data, Presentation.Conversation.ImageEditorClient client, CancellationToken token)
    {
        if (data.Contains(StandardDataFormats.StorageItems))
        {
            IReadOnlyList<IStorageItem> items = await data.GetStorageItemsAsync();
            if (items is not [StorageFile file])
            {
                throw new IOException("Choose one image to edit.");
            }

            using Stream source = await file.OpenStreamForReadAsync().ConfigureAwait(true);
            return await PrepareAsync(source, client, token).ConfigureAwait(true);
        }

        if (data.Contains("PNG") && await data.GetDataAsync("PNG") is IRandomAccessStream png)
        {
            using (png)
            {
                png.Seek(0);
                using Stream source = png.AsStreamForRead();
                return await PrepareAsync(source, client, token).ConfigureAwait(true);
            }
        }

        if (!data.Contains(StandardDataFormats.Bitmap))
        {
            throw new IOException("Choose a PNG, JPEG, WebP or BMP to edit.");
        }

        using var encoded = new InMemoryRandomAccessStream();
        await ComposerImages.EncodeBitmapAsync(data, encoded).ConfigureAwait(true);
        using Stream bitmap = encoded.AsStreamForRead();
        return await PrepareAsync(bitmap, client, token).ConfigureAwait(true);
    }

    private static async Task<ImageCanvasBody> PrepareAsync(Stream source, Presentation.Conversation.ImageEditorClient client, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Length is <= 0 or > ImageStudio.MaxImportBytes)
        {
            throw new IOException("Choose a still image up to 20 MB.");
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
