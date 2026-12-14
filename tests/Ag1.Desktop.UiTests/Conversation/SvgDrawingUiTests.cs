using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>
/// A model's drawing in an unseen window against a real Host (images of 2026-12-04, D-P8-82): its text, which WinUI's SVG renderer
/// does not draw, is laid over the picture as text the window holds, styled by a class rule, and the drawing's accessible name says
/// its words. The drawing is shown on its light surface, which fills its box, in the transcript and in the larger view.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SvgDrawingUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_drawings_labels_are_in_the_window_over_it_and_in_its_name()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        const string Answer = "Here it is:\n\n```svg\n<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\">\n"
            + "<style>.title { font: bold 14px sans-serif; fill: #333 }</style>\n"
            + "<text class=\"title\" x=\"100\" y=\"50\" text-anchor=\"middle\" dominant-baseline=\"middle\">Quarterly sales</text>\n"
            + "</svg>\n```";
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say(Answer)));
        await host.PromptAsync(session, "Draw a title card.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        IReadOnlyList<Element> shown = await app.UntilAsync(
            static visible => visible.Any(static element => element.AutomationId.EndsWith(".drawing", StringComparison.Ordinal)),
            "the drawing",
            Ct);

        Element drawing = shown.Single(static element => element.AutomationId.EndsWith(".drawing", StringComparison.Ordinal));
        Assert.Equal("Drawing, 200 by 100, with the words: Quarterly sales. Opens it larger", drawing.Name);
        Element label = shown.Single(static element => string.Equals(element.Name, "Quarterly sales", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, static element => element.Name.StartsWith("Some text in this drawing", StringComparison.Ordinal));

        // Anchored in the middle at x 100 of 200, its middle line on y 50 of 100: centred across, and near the middle down.
        Windows.Win32.Foundation.RECT box = drawing.Native.CurrentBoundingRectangle;
        Windows.Win32.Foundation.RECT text = label.Native.CurrentBoundingRectangle;
        double across = ((text.left + text.right) / 2d - box.left) / (box.right - box.left);
        double down = ((text.top + text.bottom) / 2d - box.top) / (box.bottom - box.top);
        Assert.InRange(across, 0.48, 0.52);
        Assert.InRange(down, 0.4, 0.56);
        Assert.InRange(text.right - text.left, (box.right - box.left) * 0.4, (box.right - box.left) * 0.75);

        // The drawing, which paints no ground of its own, sits on the light surface, which fills its 2:1 box and nothing else.
        WindowCapture thumbnail = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        (int Width, int Height, double Filled) surface = Assert.Single(Surfaces(thumbnail));
        Windows.Win32.Foundation.RECT window = app.Window.CurrentBoundingRectangle;
        double share = (double)(box.right - box.left) / (window.right - window.left);
        Assert.InRange((double)surface.Width / thumbnail.Width, share - 0.01, share + 0.01);
        AssertDrawingSurface(surface);

        // Opened larger, the drawing shows its text there too, on the same surface.
        drawing.Invoke();
        await app.UntilAsync(static visible => visible.Count(static element => string.Equals(element.Name, "Quarterly sales", StringComparison.Ordinal)) == 2, "the label in the larger view", Ct);
        IReadOnlyList<(int Width, int Height, double Filled)> opened = Surfaces(WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400)));
        Assert.NotEmpty(opened);
        Assert.All(opened, AssertDrawingSurface);
    }

    private static void AssertDrawingSurface((int Width, int Height, double Filled) surface)
    {
        Assert.InRange((double)surface.Width / surface.Height, 1.94, 2.06);

        // Only the label and the rounded corners' softened pixels are not the surface's own colour.
        Assert.InRange(surface.Filled, 0.85, 1);
    }

    /// <summary>Each connected patch of the drawing surface's colour (#f4f4f4) of at least 1,000 pixels: its bounds and the share of them it fills.</summary>
    private static List<(int Width, int Height, double Filled)> Surfaces(WindowCapture capture)
    {
        const uint Surface = 0xf4f4f4;
        bool[] seen = new bool[capture.Pixels.Length];
        var found = new List<(int Width, int Height, double Filled)>();
        var next = new Stack<int>();
        for (int start = 0; start < capture.Pixels.Length; start++)
        {
            if (seen[start] || capture.Pixels[start] != Surface)
            {
                continue;
            }

            (int left, int top, int right, int bottom, int count) = (int.MaxValue, int.MaxValue, -1, -1, 0);
            seen[start] = true;
            next.Push(start);
            while (next.TryPop(out int at))
            {
                (int y, int x) = Math.DivRem(at, capture.Width);
                (left, top, right, bottom, count) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y), count + 1);
                Visit(x > 0 ? at - 1 : -1);
                Visit(x < capture.Width - 1 ? at + 1 : -1);
                Visit(at - capture.Width);
                Visit(at + capture.Width);
            }

            if (count >= 1_000)
            {
                int width = right - left + 1;
                int height = bottom - top + 1;
                found.Add((width, height, (double)count / (width * height)));
            }
        }

        return found;

        void Visit(int near)
        {
            if (near >= 0 && near < capture.Pixels.Length && !seen[near] && capture.Pixels[near] == Surface)
            {
                seen[near] = true;
                next.Push(near);
            }
        }
    }
}
