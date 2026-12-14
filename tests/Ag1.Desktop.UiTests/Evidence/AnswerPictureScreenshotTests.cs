using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of the pictures a model shows (images out of 2026-12-05, row D-P8-110): a PNG and an SVG drawing the answer names
/// stand where it names them, a missing file and a web address are each one quiet line. Every step goes through UI Automation in an unseen
/// window; nothing types, presses a key or shows a window. The captures are kept in <c>artifacts/ui/P8</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class AnswerPictureScreenshotTests
{
    private const string Answer = """
        The chart is in `out/chart.png`:

        ![Sales by month](out/chart.png)

        And the mark I drew, as an SVG:

        ![Mark](mark.svg)

        The old chart is gone: ![Old chart](old.png)

        The reference picture: ![Reference](https://example.com/ref.png)
        """;

    private const string Mark = """
        <svg xmlns="http://www.w3.org/2000/svg" width="240" height="120" viewBox="0 0 240 120">
          <rect x="4" y="4" width="232" height="112" rx="14" fill="#1f2a44"/>
          <circle cx="60" cy="60" r="34" fill="#5b8def"/>
          <rect x="110" y="34" width="100" height="14" rx="7" fill="#e7ecf5"/>
          <rect x="110" y="62" width="70" height="14" rx="7" fill="#9fb3d9"/>
        </svg>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pictures_an_answer_names_stand_where_it_names_them_and_a_missing_or_web_one_is_a_line()
    {
        // image.read is the owner's, so the unseen app runs as the owner it asks to be, as for a person on the installed Host.
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say(Answer)));
        string folder = host.WorkspaceOf(session);
        Directory.CreateDirectory(Path.Combine(folder, "out"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "out", "chart.png"), await ChartAsync(480, 240), Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "mark.svg"), Mark, Ct);
        await host.PromptAsync(session, "Draw the sales chart and a mark.");
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Picture Sales by month, 480 by 240 pixels", StringComparison.Ordinal))
            && !visible.Any(static element => element.AutomationId.EndsWith(".waiting", StringComparison.Ordinal)), "the chart and the drawing", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.Contains("pictures from the web are not loaded", StringComparison.OrdinalIgnoreCase)), "the web line", Ct);
        Keep(app, "desktop-graphite-answer-pictures");
    }

    /// <summary>A bar chart of <paramref name="width"/> by <paramref name="height"/> pixels, as a PNG.</summary>
    private static async Task<byte[]> ChartAsync(int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        int[] bars = [60, 95, 80, 140, 120, 175, 160, 205];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = ((y * width) + x) * 4;
                int bar = x / (width / bars.Length);
                bool inBar = x % (width / bars.Length) is > 10 and < 50 && height - y < bars[Math.Min(bar, bars.Length - 1)];
                (byte b, byte g, byte r) = inBar ? ((byte)239, (byte)141, (byte)91) : ((byte)250, (byte)246, (byte)244);
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (b, g, r, 255);
            }
        }

        using var target = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, target);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, pixels);
        await encoder.FlushAsync();
        byte[] bytes = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P8");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
