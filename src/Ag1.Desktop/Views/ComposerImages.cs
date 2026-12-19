using System.Globalization;
using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Ag1.Desktop.Views;

/// <summary>
/// Images in the composer (images of 2026-12-04, D-P8-75). A picture pasted from the clipboard is written as a PNG file in the app's
/// own temporary folder and attached as any image file is; the clipboard's own PNG is kept as it is, and a bitmap is encoded by Windows'
/// encoder. Files pasted after a copy in Explorer are attached as files. An attached image shows as a small picture made by Windows'
/// thumbnail service. What the app pasted is removed a day later.
/// </summary>
internal static class ComposerImages
{
    /// <summary>The side of a thumbnail in the composer.</summary>
    public const int ThumbnailSide = 28;

    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>Where pasted pictures are written: the app's own folder under the user's temporary folder.</summary>
    public static string PastedFolder => Path.Combine(Path.GetTempPath(), "AG1 Sharp", "pasted");

    internal static DataPackageView? ClipboardContent()
    {
        try
        {
            return Clipboard.GetContent();
        }
        catch (Exception busy) when (busy is COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static bool HasImage(DataPackageView data) => data.Contains(StandardDataFormats.StorageItems)
        || data.Contains(StandardDataFormats.Bitmap) || data.Contains("PNG");

    /// <summary>Whether a paste of <paramref name="data"/> attaches rather than types: files, or a picture with no words beside it.</summary>
    public static bool Attaches(DataPackageView data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Contains(StandardDataFormats.Text))
        {
            return false;
        }

        return HasImage(data);
    }

    /// <summary>The paths a paste of <paramref name="data"/> attaches: the files copied, or the picture written as a PNG file.</summary>
    public static async Task<IReadOnlyList<string>> PathsAsync(DataPackageView data, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(time);
        if (data.Contains(StandardDataFormats.StorageItems))
        {
            IReadOnlyList<IStorageItem> items = await data.GetStorageItemsAsync();
            return [.. items.OfType<StorageFile>().Select(static file => file.Path)];
        }

        if (data.Contains("PNG") && await data.GetDataAsync("PNG") is IRandomAccessStream png)
        {
            using (png)
            {
                return [await KeepAsync(png, time).ConfigureAwait(true)];
            }
        }

        using var encoded = new InMemoryRandomAccessStream();
        await EncodeBitmapAsync(data, encoded).ConfigureAwait(true);
        return [await KeepAsync(encoded, time).ConfigureAwait(true)];
    }

    private static async Task<string> KeepAsync(IRandomAccessStream source, TimeProvider time)
    {
        ulong length = source.Size;
        if (length is 0 or > (ulong)Contracts.Model.ImageLimits.MaxSourceBytes)
        {
            throw new InvalidDataException("Choose an image up to 20 MB.");
        }

        source.Seek(0);
        using Stream input = source.AsStreamForRead();
        var bytes = new byte[(int)length];
        await input.ReadExactlyAsync(bytes).ConfigureAwait(true);
        return await StageAsync(bytes, time, CancellationToken.None).ConfigureAwait(true);
    }

    internal static async Task EncodeBitmapAsync(DataPackageView data, IRandomAccessStream encoded)
    {
        RandomAccessStreamReference reference = await data.GetBitmapAsync();
        using IRandomAccessStreamWithContentType bitmap = await reference.OpenReadAsync();
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(bitmap);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 32_000_000)
        {
            throw new IOException("Choose a smaller image or open it as a file.");
        }

        using SoftwareBitmap pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded);
        encoder.SetSoftwareBitmap(pixels);
        await encoder.FlushAsync();
        encoded.Seek(0);
    }

    /// <summary>Draws <paramref name="file"/>'s thumbnail into <paramref name="image"/>; one Windows cannot make leaves the box empty.</summary>
    public static async Task ThumbnailAsync(Microsoft.UI.Xaml.Controls.Image image, AttachedFile file)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            StorageFile stored = await StorageFile.GetFileFromPathAsync(file.FullPath);
            using StorageItemThumbnail thumbnail = await stored.GetThumbnailAsync(ThumbnailMode.SingleItem, ThumbnailSide * 2, ThumbnailOptions.ResizeThumbnail);
            var bitmap = new BitmapImage { DecodePixelHeight = ThumbnailSide * 2, DecodePixelType = DecodePixelType.Physical };
            await bitmap.SetSourceAsync(thumbnail);
            image.Source = bitmap;
        }
        catch (Exception missing) when (missing is IOException or UnauthorizedAccessException or ArgumentException or COMException)
        {
            // The box keeps its size; the name beside it says which file it is.
        }
    }

    /// <summary>An explicit editor attachment follows the same temporary-file lifecycle as a pasted picture.</summary>
    internal static async Task<string> StageAsync(ReadOnlyMemory<byte> png, TimeProvider time, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(PastedFolder);
        RemoveOld(time);
        string path = FreeName(time.GetLocalNow());
        await using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.WriteAsync(png, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>A file name for a picture pasted at <paramref name="now"/> that no file in the folder has yet.</summary>
    private static string FreeName(DateTimeOffset now)
    {
        string stem = "Pasted image " + now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        string path = Path.Combine(PastedFolder, stem + ".png");
        for (int again = 2; File.Exists(path); again++)
        {
            path = Path.Combine(PastedFolder, stem + " (" + again.ToString(CultureInfo.InvariantCulture) + ").png");
        }

        return path;
    }

    /// <summary>Removes what the app pasted more than a day ago; the Host keeps every image it was sent in the session itself.</summary>
    private static void RemoveOld(TimeProvider time)
    {
        DateTime before = (time.GetUtcNow() - Kept).UtcDateTime;
        foreach (string old in Directory.EnumerateFiles(PastedFolder, "Pasted image *.png"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(old) < before)
                {
                    File.Delete(old);
                }
            }
            catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
            {
                // Removed next time.
            }
        }
    }
}
