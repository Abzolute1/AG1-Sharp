using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The board's pictures and the frame the owner points at, by the owner's decision of 2026-12-05 (plan revisions 183 and 184, rows D-P8-106
/// and D-P8-107), in an unseen window against a real Host. A scripted model that can see takes a picture of one frame: the picture is the
/// frame at its own size and shows its document, the same after the owner has zoomed in and panned the frame out of view, and the
/// owner's board is as it was afterwards, with no still picture left over it. A click on a frame names its file in the message box as an
/// attached file is shown; another frame takes its place; moving a frame adds nothing; a click on the empty board takes it out; a frame
/// in use is named once and its clicks are the page's (sending it is the composer's own, in BoardPickTests). The window is kept in
/// <c>artifacts/board/v2</c>: three frames, one selected with its file in the message box, and the board over the whole window; the
/// model's two frame pictures are kept beside them. Every gesture is the browser's own input event given to the page.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardPickPictureUiTests
{
    private const string Page = "<!DOCTYPE html><html><head>{0}<title>{1}</title><style>html, body { margin: 0; height: 100%; background: {2}; color: #fff; font: 600 28px/36px 'Segoe UI', sans-serif; } h1 { margin: 0; padding: 40px; font: inherit; }</style></head><body><h1>{1}</h1></body></html>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "board", "v2");

    [Fact]
    public async Task A_frames_picture_is_the_frame_at_its_own_size_at_any_zoom_and_a_click_names_its_file_for_the_message()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        // An earlier chat, so that the desktop opens on its chats rather than on choosing a first model; the chat of the mockups starts once
        // the desktop is there, so that the desktop's own start asks nothing of its scripted model.
        await host.PromptAsync(await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done."))), "Hello.");
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(Transcript());
        string mockups = Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(session), "mockups")).FullName;
        await WriteAsync(mockups, "home.html", "Home", null, "#2d6cdf");
        await WriteAsync(mockups, "card.html", "Card", "width=640,height=480", "#c2410c");
        await WriteAsync(mockups, "phone.html", "Phone", "width=390,height=844", "#15803d");
        await host.PromptAsync(session, "Draw three mockups to compare.");
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await host.ApproveEverythingAsync();
        TestClient owner = await host.OwnerClientAsync();
        var hand = new BoardHand(host.Options.DataDirectory);

        // The model opens the board and takes a picture of the phone: the frame at its own size, its document's colour.
        TurnResultBody looked = await owner.PromptAsync(SessionId.Parse(session), "Look at the phone mockup.");
        Assert.True(looked.Outcome == Ag1.Contracts.Events.TurnOutcome.EndTurn, looked.ToString());
        Assert.StartsWith("Opened the board of mockups/.", await TextAsync(owner, session, "c1"), StringComparison.Ordinal);
        await hand.UntilAsync("document.querySelectorAll('.frame iframe.shown').length === 3", "the board's frames");
        await hand.RestAsync();
        Directory.CreateDirectory(Pictures);
        Keep(app, "board-three-frames");
        string view = await ViewAsync(hand);
        byte[] first = await PictureAsync(host, owner, session, "c2", "phone.html", 390, 844, (0x15, 0x80, 0x3d));

        // The owner zooms in on the home page until the phone is no longer all in view; the next picture of it is the same, and of the home
        // page its own 1280 by 800, which the view no longer holds either.
        (double x, double y, double width, double height) = await hand.FrameAsync("home.html");
        await hand.WheelAsync(x + 40, y + 40, 0, -480, ctrl: true);
        await hand.RestAsync();
        (x, y, width, height) = await hand.FrameAsync("phone.html");
        (double across, double down) = (await Number(hand, "innerWidth"), await Number(hand, "innerHeight"));
        Assert.True(x < 0 || y < 0 || x + width > across || y + height > down, $"The phone is still all in view at {x},{y} {width}x{height}.");
        string zoomed = await ViewAsync(hand);
        await host.PromptAsync(session, "Look again, and at the home page.");
        byte[] again = await PictureAsync(host, owner, session, "c3", "phone.html", 390, 844, (0x15, 0x80, 0x3d));
        byte[] home = await PictureAsync(host, owner, session, "c4", "home.html", 1280, 800, (0x2d, 0x6c, 0xdf));
        Assert.Equal(Size(first), Size(again));
        Assert.StartsWith("A picture of the board of mockups/ as the owner sees it", await TextAsync(owner, session, "c5"), StringComparison.Ordinal);
        await File.WriteAllBytesAsync(Path.Combine(Pictures, "model-picture-phone.png"), again, Ct);
        await File.WriteAllBytesAsync(Path.Combine(Pictures, "model-picture-home.png"), home, Ct);

        // The owner's board is as it was: the same view and places, no still picture over it.
        Assert.Equal(zoomed, await ViewAsync(hand));
        Assert.False(string.Equals(view, zoomed, StringComparison.Ordinal), "The zoom did not change the view.");
        Assert.Equal("true", await hand.EvaluateAsync("!document.querySelector('.still')"));
        await hand.KeyAsync("0", "Digit0", 0x30, "0");
        await hand.RestAsync();
        await PickAsync(app, hand);
        await WholeWindowAsync(app);
    }

    /// <summary>A click names the frame's file; another takes its place; a move adds nothing; the empty board takes it out; a frame in use is named once.</summary>
    private static async Task PickAsync(DesktopApp app, BoardHand hand)
    {
        await ClickFrameAsync(hand, "card.html");
        await NamedAsync(app, "card.html");
        Keep(app, "board-selected-in-message");
        await ClickFrameAsync(hand, "home.html");
        await NamedAsync(app, "home.html");

        (double x, double y, double width, double height) = await hand.FrameAsync("home.html");
        await hand.DragAsync(x + (width / 2), y + (height / 2), x + (width / 2), y + (height / 2) + 24);
        await hand.RestAsync();
        await NamedAsync(app, "home.html");

        await hand.ClickAsync(16, 16);
        _ = await app.UntilAsync(static shown => !shown.Any(static element => string.Equals(element.AutomationId, "composer.attachments.remove", StringComparison.Ordinal)), "no file in the message", Ct);

        // A frame in use: the double click names it once, and a click inside it is the page's, so the name stays as it is.
        (x, y, width, height) = await hand.FrameAsync("phone.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2), count: 2);
        await hand.UntilAsync("document.querySelector('.label.using')", "the phone in use");
        await NamedAsync(app, "phone.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 3));
        await NamedAsync(app, "phone.html");
        Assert.Equal("true", await hand.EvaluateAsync("Boolean(document.querySelector('.label.using'))"));
    }

    /// <summary>The board takes the whole window; the file named stays named for the message.</summary>
    private static async Task WholeWindowAsync(DesktopApp app)
    {
        (await app.ElementAsync("preview.wide", Ct)).Invoke();
        _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.wide", StringComparison.Ordinal) && string.Equals(element.Name, "Give the chat back", StringComparison.Ordinal)), "the board over the whole window", Ct);
        Keep(app, "board-whole-window");
    }

    /// <summary>Exactly one file is named in the message: <paramref name="file"/>.</summary>
    private static async Task NamedAsync(DesktopApp app, string file)
    {
        string name = "Remove " + file + " from the message";
        IReadOnlyList<Element> shown = await app.UntilAsync(shown => shown.Any(element => string.Equals(element.Name, name, StringComparison.Ordinal)), file + " in the message", Ct);
        Assert.Single(shown, static element => string.Equals(element.AutomationId, "composer.attachments.remove", StringComparison.Ordinal));
    }

    private static async Task ClickFrameAsync(BoardHand hand, string file)
    {
        (double x, double y, double width, double height) = await hand.FrameAsync(file);
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync($"document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === '{file}'", file + " selected");
    }

    /// <summary>The picture call <paramref name="call"/> took, read from the blob store by the digest its result names: its size and colour checked.</summary>
    private static async Task<byte[]> PictureAsync(DesktopHost host, TestClient owner, string session, string call, string file, int width, int height, (byte R, byte G, byte B) colour)
    {
        using JsonDocument data = await DataAsync(owner, session, call);
        string text = data.RootElement.GetProperty("text").GetString()!;
        Assert.Contains($"A picture of the frame {file} at its own size, {width}x{height} CSS pixels", text, StringComparison.Ordinal);
        JsonElement picture = data.RootElement.GetProperty("picture");
        string hex = picture.GetProperty("sha256").GetString()!.Split(':')[^1];
        string stored = Assert.Single(Directory.EnumerateFiles(host.Options.DataDirectory, hex[2..], SearchOption.AllDirectories));
        byte[] bytes = await File.ReadAllBytesAsync(stored, Ct);
        (int shownWidth, int shownHeight, byte[] pixels) = await DecodeAsync(bytes);
        Assert.Equal((picture.GetProperty("width").GetInt32(), picture.GetProperty("height").GetInt32()), (shownWidth, shownHeight));
        Assert.InRange((double)shownWidth / shownHeight, ((double)width / height) - 0.01, ((double)width / height) + 0.01);
        Assert.True(Math.Max(shownWidth, shownHeight) <= 1568, $"The picture is {shownWidth}x{shownHeight}.");
        Assert.True(shownWidth >= Math.Min(width, 1000), $"The picture of {file} is only {shownWidth} wide.");

        // Below its heading it is the document's own background and nothing else: the frame's document was drawn, not the board or a blank,
        // and no other frame, label or ring lies over it.
        int others = 0;
        int all = 0;
        for (int y = shownHeight / 4; y < shownHeight - 4; y++)
        {
            for (int x = 4; x < shownWidth - 4; x++, all++)
            {
                int at = ((y * shownWidth) + x) * 4;
                if (Math.Abs(pixels[at + 2] - colour.R) > 6 || Math.Abs(pixels[at + 1] - colour.G) > 6 || Math.Abs(pixels[at] - colour.B) > 6)
                {
                    others++;
                }
            }
        }

        Assert.True(others * 2000L <= all, $"In the picture of {file}, {others} of {all} pixels below its heading are not its page's #{colour.R:x2}{colour.G:x2}{colour.B:x2}.");
        return bytes;
    }

    private static async Task<(int Width, int Height, byte[] Pixels)> DecodeAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        _ = await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
        PixelDataProvider pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return ((int)decoder.PixelWidth, (int)decoder.PixelHeight, pixels.DetachPixelData());
    }

    private static (int Width, int Height) Size(byte[] png) =>
        (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));

    private static async Task<JsonDocument> DataAsync(TestClient owner, string session, string call)
    {
        CallResultBody body = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), call));
        Assert.True(body.IsError != true && body.Text.Length > 0, call + " " + body.Outcome + ": " + body.Detail);
        return JsonDocument.Parse(body.Text);
    }

    private static async Task<string> TextAsync(TestClient owner, string session, string call)
    {
        using JsonDocument data = await DataAsync(owner, session, call);
        return data.RootElement.GetProperty("text").GetString()!;
    }

    private static async Task<double> Number(BoardHand hand, string expression) =>
        double.Parse(await hand.EvaluateAsync(expression), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The board's view: the surface's transform and each frame's place and size.</summary>
    private static async Task<string> ViewAsync(BoardHand hand)
    {
        string view = await hand.EvaluateAsync(
            "JSON.stringify({ surface: document.getElementById('layer').style.transform, "
            + "frames: [...document.querySelectorAll('.frame')].map((f) => f.dataset.file + ' ' + f.style.transform + ' ' + f.style.width + ' ' + f.style.height).sort() })");
        using JsonDocument text = JsonDocument.Parse(view);
        return text.RootElement.GetString()!;
    }

    private static async Task WriteAsync(string folder, string file, string title, string? size, string background)
    {
        string meta = size is null ? string.Empty : "<meta name=\"ag1s-frame\" content=\"" + size + "\">";
        string page = Page.Replace("{0}", meta, StringComparison.Ordinal).Replace("{1}", title, StringComparison.Ordinal).Replace("{2}", background, StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(folder, file), page, Ct);
    }

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }

    /// <summary>The scripted model: three mockups said; the board and a picture of the phone; then the phone again, the home page and the board as a whole.</summary>
    private static string Transcript() => DesktopHost.Script(
        ModelScript.Say("I drew three mockups in mockups/: the home page, a card and the phone screen."),
        Call("c1", "preview", """{"action":"open","target":"mockups/"}"""),
        Call("c2", "preview", """{"action":"picture","frame":"phone.html"}"""),
        ModelScript.Say("The phone is green."),
        Call("c3", "preview", """{"action":"picture","frame":"phone.html"}"""),
        Call("c4", "preview", """{"action":"picture","frame":"home.html"}"""),
        Call("c5", "preview", """{"action":"picture"}"""),
        ModelScript.Say("Both are as drawn."),
        ModelScript.Say("Done."));

    private static IReadOnlyList<Contracts.Model.ModelEvent> Call(string id, string tool, string arguments) => ModelScript.Call((id, tool, arguments));
}
