using System.Globalization;
using Ag1.Desktop.Presentation.Preview;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Ag1.Desktop.Views.Preview;

/// <summary>
/// Keeps a mockup the owner pressed Save on (the owner's request of 2026-12-10): Windows' own save dialog, which offers the version shown
/// as a web page, whole in itself, or as a picture of its frame at its own size; the file is written only once the owner chose where.
/// </summary>
internal static class MockupKeeper
{
    private const string PageType = ".html";
    private const string PictureType = ".png";

    /// <summary>Asks where to keep <paramref name="mockup"/> and writes it there, over the window <paramref name="window"/>.</summary>
    public static async Task KeepAsync(MockupDesk desk, MockupReference mockup, nint window)
    {
        ArgumentNullException.ThrowIfNull(desk);
        ArgumentNullException.ThrowIfNull(mockup);
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = string.Create(CultureInfo.InvariantCulture, $"{mockup.Name}-v{mockup.Version}"),
            CommitButtonText = "Save",
        };
        picker.FileTypeChoices.Add("Web page", [PageType]);
        picker.FileTypeChoices.Add("Picture", [PictureType]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
        if (await picker.PickSaveFileAsync() is not { } chosen)
        {
            return;
        }

        // A Save that keeps nothing says so in the pane, where the owner pressed it, rather than leaving them to find no file.
        try
        {
            if (string.Equals(chosen.FileType, PictureType, StringComparison.OrdinalIgnoreCase))
            {
                if (await desk.PictureAsync(mockup.Name, CancellationToken.None).ConfigureAwait(true) is not { } picture)
                {
                    _ = desk.TellOwner(MockupWords.NotSaved(mockup.Name, mockup.Version));
                    return;
                }

                await FileIO.WriteBytesAsync(chosen, picture);
            }
            else
            {
                if (await desk.PageAsync(mockup.Name, mockup.Version, CancellationToken.None).ConfigureAwait(true) is not { } page)
                {
                    _ = desk.TellOwner(MockupWords.NotSaved(mockup.Name, mockup.Version));
                    return;
                }

                await FileIO.WriteTextAsync(chosen, page, Windows.Storage.Streams.UnicodeEncoding.Utf8);
            }
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            _ = desk.TellOwner(MockupWords.NotSaved(mockup.Name, mockup.Version, "the file could not be written (" + unwritten.Message.Trim() + ")."));
        }
    }
}
