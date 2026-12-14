using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A model's SVG drawing above its code (images of 2026-12-04, D-P8-77): an <c>svg</c> or <c>xml</c> code block holding a drawing is
/// drawn once it is complete, after <see cref="SvgCleaner"/> has cut it down to what is safe, by WinUI's own SVG renderer at the size
/// the cleaner gives, never larger than the column; its code folds under it. A drawing that cannot be shown leaves its code open and
/// says why in one sentence. The renderer draws no text, so the drawing's text is laid over the picture (<see cref="SvgLabels"/>,
/// D-P8-82), in the thumbnail, the larger view and the picture copied; the file saved holds it as SVG text. It is shown on a plain
/// light surface that fills its box (Ag1DrawingSurfaceBrush), as drawings are made for a white page; the file saved has none. Each
/// drawing opens larger, copies as a picture and saves as its cleaned SVG.
/// </summary>
internal sealed class SvgFigure
{
    private readonly StackPanel _panel = new() { Spacing = 6, Padding = new Thickness(12, 12, 12, 8) };
    private readonly TextBlock _note = Ui.Text("Ag1TextCaption");
    private string? _cleaned;

    /// <summary>A drawing; <paramref name="bare"/> for one that stands in an answer on its own, not in a code block's padding (images out of 2026-12-05).</summary>
    public SvgFigure(bool bare = false)
    {
        _panel.Padding = bare ? new Thickness(0) : _panel.Padding;
        _note.TextWrapping = TextWrapping.Wrap;
        _panel.Visibility = Visibility.Collapsed;
    }

    /// <summary>The drawing and its sentence, between the code block's header and its code.</summary>
    public FrameworkElement Element => _panel;

    /// <summary>Whether the drawing is shown, so its code folds under it.</summary>
    public bool Drawn { get; private set; }

    /// <summary>Whether <paramref name="block"/> is a drawing: an <c>svg</c> or <c>xml</c> block whose code holds an <c>svg</c> element.</summary>
    public static bool Takes(MarkdownBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return (string.Equals(block.Language, "svg", StringComparison.OrdinalIgnoreCase) || string.Equals(block.Language, "xml", StringComparison.OrdinalIgnoreCase))
            && block.Code.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Shows <paramref name="code"/>: drawn once it ends with its closing tag, as a streaming drawing does only when it is whole; until
    /// then nothing is drawn and the code shows as it arrives.
    /// </summary>
    /// <param name="code">The drawing's SVG.</param>
    /// <param name="id">The automation id its parts start from.</param>
    /// <param name="whole">Whether the drawing is whole, as a kept file is, so it is drawn whatever it ends with.</param>
    public void Show(string code, string id, bool whole = false)
    {
        if (string.Equals(code, _cleaned, StringComparison.Ordinal))
        {
            return;
        }

        _cleaned = code;
        _panel.Children.Clear();
        Drawn = false;
        if (!whole && !code.TrimEnd().EndsWith("</svg>", StringComparison.OrdinalIgnoreCase))
        {
            _panel.Visibility = Visibility.Collapsed;
            return;
        }

        SvgDrawing drawing = SvgCleaner.Clean(code);
        if (drawing.Svg is not { } svg)
        {
            _note.Text = drawing.Problem ?? SvgCleaner.Unreadable;
            _panel.Children.Add(_note);
            _panel.Visibility = Visibility.Visible;
            return;
        }

        Button? shown = null;
        byte[] bytes = svg.ToArray();
        byte[] file = (drawing.File ?? svg).ToArray();
        var picture = new Picture("Drawing.svg", drawing.Width, drawing.Height, side => DrawAsync(bytes, drawing, side), () => Task.FromResult<PictureFile?>(new PictureFile(file, ".svg", "SVG drawing")))
        {
            ClipboardAsync = () => RenderedAsync(shown),
            Layer = (width, height) => SvgLabels.Layer(drawing, width, height),
            Surface = "Ag1DrawingSurfaceBrush",
        };
        string words = drawing.Words;
        string name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Drawing, {Math.Round(drawing.Width)} by {Math.Round(drawing.Height)}");
        shown = Pictures.Thumbnail(picture, drawing.Width, drawing.Height, id + ".drawing", words.Length == 0 ? name : string.Concat(name, ", with the words: ", words));

        // Never wider than the column: a narrow window shows it smaller, with its shape kept.
        _panel.Children.Add(new Viewbox { Child = shown, StretchDirection = StretchDirection.DownOnly, MaxWidth = drawing.Width, HorizontalAlignment = HorizontalAlignment.Left });
        if (drawing.DroppedText)
        {
            _note.Text = SvgCleaner.TextLeftOut;
            _panel.Children.Add(_note);
        }

        _panel.Visibility = Visibility.Visible;
        Drawn = true;
    }

    /// <summary>
    /// The drawing <paramref name="code"/> as a picture called <paramref name="name"/>, cleaned and drawn as a code block's is, for the
    /// session panel's Outputs (row D-P8-118); null when nothing of it can be drawn.
    /// </summary>
    public static Picture? PictureOf(string code, string name)
    {
        SvgDrawing drawing = SvgCleaner.Clean(code);
        if (drawing.Svg is not { } svg)
        {
            return null;
        }

        byte[] bytes = svg.ToArray();
        byte[] file = (drawing.File ?? svg).ToArray();
        return new Picture(name, drawing.Width, drawing.Height, side => DrawAsync(bytes, drawing, side), () => Task.FromResult<PictureFile?>(new PictureFile(file, ".svg", "SVG drawing")))
        {
            Layer = (width, height) => SvgLabels.Layer(drawing, width, height),
            Surface = "Ag1DrawingSurfaceBrush",
        };
    }

    /// <summary>The drawing at most <paramref name="side"/> pixels on its longer side, by WinUI's SVG renderer; null when it cannot draw it.</summary>
    private static async Task<ImageSource?> DrawAsync(byte[] svg, SvgDrawing drawing, int side)
    {
        double scale = side / Math.Max(drawing.Width, drawing.Height);
        var source = new SvgImageSource { RasterizePixelWidth = Math.Max(1, drawing.Width * scale), RasterizePixelHeight = Math.Max(1, drawing.Height * scale) };
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(svg.AsBuffer());
        stream.Seek(0);
        return await source.SetSourceAsync(stream) == SvgImageSourceLoadStatus.Success ? source : null;
    }

    /// <summary>The drawing as shown, its text included, as a PNG for the clipboard, which takes pictures rather than SVG; null when it is not on screen.</summary>
    internal static async Task<PictureFile?> RenderedAsync(FrameworkElement? shown)
    {
        if (shown is null || shown.XamlRoot is null)
        {
            return null;
        }

        var target = new RenderTargetBitmap();
        await target.RenderAsync(shown);
        IBuffer pixels = await target.GetPixelsAsync();
        using var encoded = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)target.PixelWidth, (uint)target.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
        byte[] bytes = new byte[encoded.Size];
        encoded.Seek(0);
        await encoded.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return new PictureFile(bytes, ".png", "PNG image");
    }
}
