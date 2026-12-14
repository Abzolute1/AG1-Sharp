using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// What each picture in the transcript offers (images of 2026-12-04): open larger, copy, save as. Larger is the app's own dialog, the
/// picture as large as the window allows and never larger than it is; copy puts its file on the clipboard as a picture; save as is
/// Windows' own save dialog.
/// </summary>
internal static class Pictures
{
    /// <summary>The thumbnail of <paramref name="picture"/> in a box of <paramref name="width"/> by <paramref name="height"/>: a button that opens it larger.</summary>
    public static Button Thumbnail(Picture picture, double width, double height, string automationId, string accessibleName)
    {
        var image = new Image { Stretch = Stretch.Uniform, Width = width, Height = height };
        var name = Ui.Text("Ag1TextCaption", picture.Name);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(8);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Visibility = Visibility.Collapsed;
        var corners = new CornerRadius(picture.Surface is null ? 8 : 6);
        var box = new Grid { Width = width, Height = height, Background = Ui.Brush(picture.Surface ?? "Ag1ControlBrush"), CornerRadius = corners };
        box.Children.Add(name);
        box.Children.Add(image);
        if (picture.Layer?.Invoke(width, height) is { } layer)
        {
            box.Children.Add(layer);
        }
        var button = new Button
        {
            Content = box,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            CornerRadius = corners,
            Width = width,
            Height = height,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, automationId);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, accessibleName + ". Opens it larger");
        ToolTipService.SetToolTip(button, picture.Name);
        button.Click += (_, _) => Faults.Run(() => OpenAsync(picture, button.XamlRoot));
        button.ContextFlyout = Menu(picture, button);
        Faults.Run(async () =>
        {
            ImageSource? drawn = await picture.DrawAsync((int)Math.Ceiling(Math.Max(width, height) * 2)).ConfigureAwait(true);
            image.Source = drawn;
            name.Visibility = drawn is null ? Visibility.Visible : Visibility.Collapsed;
        });
        return button;
    }

    /// <summary>The right-click menu of a picture: open larger, copy, save as.</summary>
    public static MenuFlyout Menu(Picture picture, FrameworkElement anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        var open = new MenuFlyoutItem { Text = "Open larger" };
        open.Click += (_, _) => Faults.Run(() => OpenAsync(picture, anchor.XamlRoot));
        var copy = new MenuFlyoutItem { Text = "Copy image" };
        copy.Click += (_, _) => Faults.Run(() => CopyAsync(picture));
        var save = new MenuFlyoutItem { Text = "Save image as…" };
        save.Click += (_, _) => Faults.Run(() => SaveAsync(picture, anchor.XamlRoot));
        var menu = new MenuFlyout();
        menu.Items.Add(open);
        menu.Items.Add(copy);
        menu.Items.Add(save);
        return menu;
    }

    /// <summary>Opens <paramref name="picture"/> in the app's dialog, as large as the window allows and never larger than it is.</summary>
    public static async Task OpenAsync(Picture picture, XamlRoot? root)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (root is null)
        {
            return;
        }

        (double width, double height) = ShownImage.Fit(picture.Width, picture.Height, Math.Max(200, root.Size.Width - 160), Math.Max(150, root.Size.Height - 260));
        var image = new Image { Stretch = Stretch.Uniform, Width = width, Height = height };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, picture.Name);
        var content = new Grid { Width = width, Height = height };
        if (picture.Surface is { } surface)
        {
            content.Background = Ui.Brush(surface);
            content.CornerRadius = new CornerRadius(6);
        }

        content.Children.Add(image);
        if (picture.Layer?.Invoke(width, height) is { } layer)
        {
            content.Children.Add(layer);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            Title = picture.Name,
            Content = content,
            PrimaryButtonText = "Copy",
            SecondaryButtonText = "Save as…",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Resources["ContentDialogMaxWidth"] = Math.Max(548, width + 48);
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            // Copying keeps the picture open; the button says it was done.
            ContentDialogButtonClickDeferral wait = args.GetDeferral();
            args.Cancel = true;
            // A drawing with no picture of its own for the clipboard (one opened from the Outputs) goes as it is drawn here.
            bool copied = picture is { ClipboardAsync: null, Surface: not null }
                ? await SvgFigure.RenderedAsync(content).ConfigureAwait(true) is { } rendered && await CopyFileAsync(rendered).ConfigureAwait(true)
                : await CopyAsync(picture).ConfigureAwait(true);
            dialog.PrimaryButtonText = copied ? "Copied" : "Could not copy";
            wait.Complete();
        };
        Faults.Run(async () => image.Source = await picture.DrawAsync((int)Math.Ceiling(Math.Max(width, height) * root.RasterizationScale)).ConfigureAwait(true));
        if (await dialog.ShowAsync() == ContentDialogResult.Secondary)
        {
            await SaveAsync(picture, root).ConfigureAwait(true);
        }
    }

    /// <summary>Puts <paramref name="picture"/>'s file on the clipboard as a picture; false when it cannot be read now.</summary>
    public static async Task<bool> CopyAsync(Picture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        return await (picture.ClipboardAsync ?? picture.FileAsync)().ConfigureAwait(true) is { } file && await CopyFileAsync(file).ConfigureAwait(true);
    }

    /// <summary>Puts <paramref name="file"/> on the clipboard as a picture.</summary>
    private static async Task<bool> CopyFileAsync(PictureFile file)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(file.Bytes.AsBuffer());
        stream.Seek(0);
        var data = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        data.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(data);

        // The clipboard takes the picture now, so it stays there after the stream is let go and after the app closes.
        Clipboard.Flush();
        return true;
    }

    /// <summary>Saves <paramref name="picture"/>'s file where the user chooses, in Windows' own save dialog.</summary>
    public static async Task SaveAsync(Picture picture, XamlRoot? root)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (root?.ContentIslandEnvironment is not { } island || await picture.FileAsync().ConfigureAwait(true) is not { } file)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(picture.Name),
            CommitButtonText = "Save",
        };
        picker.FileTypeChoices.Add(file.Kind, [file.Extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Microsoft.UI.Win32Interop.GetWindowFromWindowId(island.AppWindowId));
        if (await picker.PickSaveFileAsync() is { } chosen)
        {
            await FileIO.WriteBytesAsync(chosen, file.Bytes);
        }
    }

    /// <summary>A bitmap of premultiplied BGRA pixels the Host decoded; null when they do not fill <paramref name="width"/> by <paramref name="height"/>.</summary>
    public static WriteableBitmap? Bitmap(int width, int height, byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0 || pixels.Length != (long)width * height * 4)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(width, height);
        using (Stream into = bitmap.PixelBuffer.AsStream())
        {
            into.Write(pixels);
        }

        bitmap.Invalidate();
        return bitmap;
    }
}
