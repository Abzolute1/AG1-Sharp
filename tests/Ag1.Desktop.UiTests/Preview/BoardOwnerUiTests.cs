using System.Text.Json;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The mockup board in the owner's hands (design spec P9.0b, plan revision 177), in an unseen window against a real Host, with no
/// model: the owner opens the board from the top bar, drags a frame, resizes another by its edge, zooms toward a point and pans, and finds
/// all of it again after closing the board and after starting the desktop again; a click on a frame names its file in the message box,
/// and a click on another names that one in its place (plan revision 184); a new file gets a free place and moves nothing, and a removed file's frame goes
/// and its place is forgotten. Acceptance points 3, 4 and 8 of the board's brief. Every gesture is the browser's own input event given to
/// the page: no pointer moves and no key reaches the desktop.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardOwnerUiTests
{
    private const string Page = "<!DOCTYPE html><html><head>{0}<title>{1}</title></head><body><h1>{1}</h1></body></html>";

    /// <summary>Whether a frame overlaps another on the board.</summary>
    private const string Overlaps = """
        (() => {
          const boxes = [...document.querySelectorAll('.frame')].map((f) => {
            const at = f.style.transform.match(/-?[\d.]+/g).map(Number);
            return { x: at[0], y: at[1], w: parseFloat(f.style.width), h: parseFloat(f.style.height) };
          });
          return boxes.some((a, i) => boxes.some((b, j) => i !== j && a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h));
        })()
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owners_arrangement_is_found_again_and_a_mockup_goes_into_the_message_only_by_the_owners_choice()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done.")));
        string mockups = Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(session), "mockups")).FullName;
        await WriteAsync(mockups, "a.html", "A", null);
        await WriteAsync(mockups, "b.html", "B", "width=640,height=480");
        await WriteAsync(mockups, "c.html", "C", "width=390,height=844");
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        var hand = new BoardHand(host.Options.DataDirectory);
        string arranged;
        string final;
        await using (DesktopApp app = await BoardApp.LaunchAsync(host, Ct))
        {
            await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            await OpenAsync(app, hand, session, 3);
            string placed = await PlacesAsync(hand);

            // 3. The owner drags b down by its body, widens c by its right edge, zooms toward a point and pans.
            (double x, double y, double width, double height) = await hand.FrameAsync("b.html");
            await hand.DragAsync(x + (width / 2), y + (height / 2), x + (width / 2) - 10, y + (height / 2) + 90);
            (x, y, width, height) = await hand.FrameAsync("c.html");
            await hand.DragAsync(x + width - 2, y + (height / 2), x + width + 40, y + (height / 2));
            await hand.WheelAsync(500, 400, 0, -200, ctrl: true);
            await hand.WheelAsync(500, 400, 60, 40);
            await hand.RestAsync();
            arranged = await PlacesAsync(hand);
            Assert.NotEqual(Frame(placed, "b.html")[..2], Frame(arranged, "b.html")[..2]);
            Assert.True(Frame(arranged, "c.html")[2] > 390, "c.html was not widened: " + arranged);
            Assert.Equal(Frame(placed, "a.html"), Frame(arranged, "a.html"));
            _ = await BoardUiTests.KeptLayoutAsync(host);

            // Closed and opened again: the same places, sizes, zoom and pan.
            (await app.ElementAsync("preview.close", Ct)).Invoke();
            await OpenAsync(app, hand, session, 3);
            Same(arranged, await PlacesAsync(hand));

            // 4. By the owner's decision of 2026-12-05 (plan revision 184): a click on a frame names its file in the message box, and a click
            // on another frame names that one in its place. There is no button and no key for it any more.
            await SelectAsync(hand, "b.html");
            _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Remove b.html from the message", StringComparison.Ordinal)), "b.html in the message", Ct);
            Assert.Null(Element.Find(app.Uia, app.Window, "preview.board.mention"));
            await SelectAsync(hand, "c.html");
            IReadOnlyList<Element> named = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Remove c.html from the message", StringComparison.Ordinal)), "c.html in the message", Ct);
            Assert.Single(named, static element => string.Equals(element.AutomationId, "composer.attachments.remove", StringComparison.Ordinal));

            // 8. A new file gets a free place and moves nothing; a removed file's frame goes, and its place is forgotten.
            arranged = await PlacesAsync(hand);
            await WriteAsync(mockups, "d.html", "D", "width=800,height=600");
            await hand.UntilAsync("document.querySelectorAll('.frame iframe.shown').length === 4", "the new frame");
            string grown = await PlacesAsync(hand);
            foreach (string file in (string[])["a.html", "b.html", "c.html"])
            {
                Assert.Equal(Frame(arranged, file), Frame(grown, file));
            }

            Assert.Equal("false", await hand.EvaluateAsync(Overlaps));
            File.Delete(Path.Combine(mockups, "a.html"));
            await hand.UntilAsync("!document.querySelector('.frame[data-file=\"a.html\"]') && !document.querySelector('.label[data-file=\"a.html\"]')", "a.html gone");
            await hand.RestAsync();
            final = await PlacesAsync(hand);
            Assert.DoesNotContain("\"a.html\"", final, StringComparison.Ordinal);
            string kept = await BoardUiTests.KeptLayoutAsync(host);
            Assert.DoesNotContain("a.html", kept, StringComparison.Ordinal);
            Assert.Contains("d.html", kept, StringComparison.Ordinal);
        }

        // 3. After the desktop is started again, the board is as the owner left it.
        await using DesktopApp again = await BoardApp.LaunchAsync(host, Ct);
        await OpenAsync(again, hand, session, 3);
        Same(final, await PlacesAsync(hand));
    }

    private static async Task WriteAsync(string folder, string file, string title, string? size)
    {
        string meta = size is null ? string.Empty : "<meta name=\"ag1s-frame\" content=\"" + size + "\">";
        await File.WriteAllTextAsync(Path.Combine(folder, file), Page.Replace("{0}", meta, StringComparison.Ordinal).Replace("{1}", title, StringComparison.Ordinal), Ct);
    }

    /// <summary>Selects the session and opens its board from the top bar; waits until its frames have loaded and the surface is still.</summary>
    private static async Task OpenAsync(DesktopApp app, BoardHand hand, string session, int frames)
    {
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("preview.board.open", Ct)).Invoke();
        await hand.UntilAsync($"location.pathname === '/.ag1s/board/mockups/' && document.querySelectorAll('.frame iframe.shown').length === {frames}", "the board's frames");
        await hand.RestAsync();
    }

    private static async Task SelectAsync(BoardHand hand, string file)
    {
        (double x, double y, double width, double height) = await hand.FrameAsync(file);
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync($"document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === '{file}'", file + " selected");
    }

    /// <summary>Where everything lies: the surface's pan and zoom, and each frame's place and size on the board, by file.</summary>
    private static Task<string> PlacesAsync(BoardHand hand) => hand.EvaluateAsync("""
        JSON.stringify({
          view: document.getElementById('layer').style.transform.match(/-?[\d.]+(e-?\d+)?/g).map(Number),
          frames: Object.fromEntries([...document.querySelectorAll('.frame')].map((f) => [f.dataset.file,
            [...f.style.transform.match(/-?[\d.]+/g).map(Number), parseFloat(f.style.width), parseFloat(f.style.height)]]))
        })
        """);

    private static double[] Frame(string places, string file)
    {
        using JsonDocument document = JsonDocument.Parse(Unquoted(places));
        return [.. document.RootElement.GetProperty("frames").GetProperty(file).EnumerateArray().Select(static one => one.GetDouble())];
    }

    /// <summary>The same places and sizes, and the same view to what the kept layout holds: a hundredth of a pixel, and a ten-thousandth of the zoom.</summary>
    private static void Same(string expected, string actual)
    {
        using JsonDocument was = JsonDocument.Parse(Unquoted(expected));
        using JsonDocument now = JsonDocument.Parse(Unquoted(actual));
        double[] view = [.. was.RootElement.GetProperty("view").EnumerateArray().Select(static one => one.GetDouble())];
        double[] seen = [.. now.RootElement.GetProperty("view").EnumerateArray().Select(static one => one.GetDouble())];
        Assert.Equal(3, view.Length);
        Assert.Equal(3, seen.Length);
        for (int index = 0; index < 3; index++)
        {
            double near = index == 2 ? 0.0001 : 0.01;
            Assert.InRange(seen[index], view[index] - near, view[index] + near);
        }

        string[] files = [.. was.RootElement.GetProperty("frames").EnumerateObject().Select(static one => one.Name).Order(StringComparer.Ordinal)];
        Assert.Equal(files, now.RootElement.GetProperty("frames").EnumerateObject().Select(static one => one.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (string file in files)
        {
            Assert.Equal(Frame(expected, file), Frame(actual, file));
        }
    }

    /// <summary>The JSON text a script's string result holds.</summary>
    private static string Unquoted(string result)
    {
        using JsonDocument document = JsonDocument.Parse(result);
        return document.RootElement.GetString()!;
    }
}
