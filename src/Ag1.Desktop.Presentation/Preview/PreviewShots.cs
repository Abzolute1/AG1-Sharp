using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The pictures the preview takes for a model that sees (plan revision 183, row D-P8-106), as DevTools protocol calls and their answers:
/// a part of the page in CSS pixels, captured at a scale that keeps its long side within <see cref="ImageLimits.MaxSide"/>, whatever the
/// display's pixel ratio; the Host fits and encodes it again before any model is sent it.
/// </summary>
public static class PreviewShots
{
    /// <summary>The DevTools protocol's method that captures the page.</summary>
    public const string Capture = "Page.captureScreenshot";

    /// <summary>The DevTools protocol's method that makes the page larger for a moment, so that the browser draws a frame posed beyond the view.</summary>
    public const string Grow = "Emulation.setDeviceMetricsOverride";

    /// <summary>The DevTools protocol's method that gives the page back the size of its pane.</summary>
    public const string Shrink = "Emulation.clearDeviceMetricsOverride";

    /// <summary>The DevTools protocol's method that says what the page's view and content measure.</summary>
    public const string Metrics = "Page.getLayoutMetrics";

    /// <summary>Above this many characters of base64 a PNG is taken again as a JPEG, so that the answer stays well inside one frame.</summary>
    public const int MostPngChars = 6 * 1024 * 1024;

    /// <summary>The expression that reads the display's pixel ratio in the page.</summary>
    public const string PixelRatio = "window.devicePixelRatio";

    /// <summary>
    /// The board's own call that draws one frame at its own size just beyond the right edge of the view, under a still picture of the view
    /// (<paramref name="cover"/>, a data address) so that the owner sees nothing move; it answers the part of the page to capture, or null.
    /// </summary>
    public static string Pose(string file, string cover) =>
        "window.ag1sPicture ? window.ag1sPicture.pose(" + Literal(file) + ", " + Literal(cover) + ") : null";

    /// <summary><paramref name="text"/> as a JSON string, which is a script's string literal too, every character outside ASCII escaped.</summary>
    private static string Literal(string text)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(text);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>The board's own call that puts the posed frame back and takes the still picture away.</summary>
    public const string Unpose = "window.ag1sPicture ? window.ag1sPicture.done() : false";

    /// <summary>
    /// The parameters of a capture of the part (<paramref name="x"/>, <paramref name="y"/>, <paramref name="width"/>, <paramref name="height"/>)
    /// in CSS pixels, scaled so that its long side is at most <see cref="ImageLimits.MaxSide"/> pixels on a display of <paramref name="ratio"/>;
    /// beyond the view when <paramref name="beyond"/>; as a JPEG when <paramref name="jpeg"/>.
    /// </summary>
    public static string Clip(double x, double y, double width, double height, double ratio, bool beyond, bool jpeg = false)
    {
        double scale = Fit(width, height) / Math.Max(ratio, 0.25);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("format", jpeg ? "jpeg" : "png");
            if (jpeg)
            {
                writer.WriteNumber("quality", 90);
            }

            writer.WriteStartObject("clip");
            writer.WriteNumber("x", Math.Round(x, 2));
            writer.WriteNumber("y", Math.Round(y, 2));
            writer.WriteNumber("width", Math.Round(width, 2));
            writer.WriteNumber("height", Math.Round(height, 2));
            writer.WriteNumber("scale", Math.Round(scale, 6));
            writer.WriteEndObject();
            writer.WriteBoolean("captureBeyondViewport", beyond);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// The parameters of <see cref="Grow"/>: the page made <paramref name="width"/> by <paramref name="height"/> CSS pixels, at the display's own
    /// pixel ratio; the pane still shows its part of it, under the still picture.
    /// </summary>
    public static string Room(double width, double height) => string.Create(
        CultureInfo.InvariantCulture,
        $$"""{"width":{{Math.Ceiling(width)}},"height":{{Math.Ceiling(height)}},"deviceScaleFactor":0,"mobile":false}""");

    /// <summary>The parameters of a capture of the view as it is shown, for the still picture that covers the board while a frame is away.</summary>
    public const string View = """{"format":"png"}""";

    /// <summary>The factor that brings the long side of <paramref name="width"/> by <paramref name="height"/> within the limit; 1 when it fits.</summary>
    public static double Fit(double width, double height)
    {
        double side = Math.Max(width, height);
        return side <= ImageLimits.MaxSide || side <= 0 ? 1 : ImageLimits.MaxSide / side;
    }

    /// <summary>The picture of a capture's answer, in base64; null when it has none.</summary>
    public static string? Data(string answer)
    {
        using JsonDocument document = JsonDocument.Parse(answer);
        return document.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.String && data.GetString() is { Length: > 0 } text ? text : null;
    }

    /// <summary>The view and the whole content of the page in CSS pixels, from the answer of <see cref="Metrics"/>; null when it says neither.</summary>
    public static (double X, double Y, double Width, double Height, double ContentWidth, double ContentHeight)? Measured(string answer)
    {
        using JsonDocument document = JsonDocument.Parse(answer);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("cssVisualViewport", out JsonElement view) || !root.TryGetProperty("cssContentSize", out JsonElement content))
        {
            return null;
        }

        double width = Number(view, "clientWidth");
        double height = Number(view, "clientHeight");
        return width < 1 || height < 1
            ? null
            : (Number(view, "pageX"), Number(view, "pageY"), width, height, Math.Max(Number(content, "width"), width), Math.Max(Number(content, "height"), height));
    }

    /// <summary>
    /// The part of the page the board posed its frame in, and the size the page must have for the browser to draw it there, from the board's
    /// answer; null when it posed none.
    /// </summary>
    public static (double X, double Y, double Width, double Height, double RoomWidth, double RoomHeight)? Posed(JsonElement? answer)
    {
        if (answer is not { ValueKind: JsonValueKind.Object } posed)
        {
            return null;
        }

        double x = Number(posed, "x");
        double y = Number(posed, "y");
        double width = Number(posed, "width");
        double height = Number(posed, "height");
        bool room = posed.TryGetProperty("room", out JsonElement needed) && needed.ValueKind == JsonValueKind.Object;
        double roomWidth = Math.Max(room ? Number(needed, "width") : 0, x + width);
        double roomHeight = Math.Max(room ? Number(needed, "height") : 0, y + height);
        return width < 1 || height < 1 ? null : (x, y, width, height, roomWidth, roomHeight);
    }

    /// <summary>A number of the page's answer, as a positive ratio when it is one; 1 otherwise.</summary>
    public static double Ratio(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } number && number.TryGetDouble(out double ratio) && ratio is > 0.25 and < 8 ? ratio : 1;

    /// <summary>A size in whole CSS pixels, as the answer says it: <c>1280x800</c>.</summary>
    public static string Size(double width, double height) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(width)}x{Math.Round(height)}");

    private static double Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : 0;
}
