using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The mockup board as the owner first meets it (design spec P9.0b, plan revision 177), in an unseen window against a real Host: a chat
/// whose folder holds five sample mockups (<c>fixtures/mockups</c>: a desktop page, a phone screen, a settings panel, a pricing page and an
/// SVG mark) offers its board in the top bar; one click opens it in the pane with each frame at the size its file asks for, and a double
/// click lets the pointer into one mockup. One control or Ctrl+Shift+E gives the board the whole window, fitted with room for its labels,
/// and the chat back; the choice is kept for the workspace. The pictures are kept in <c>artifacts/board</c>: the window with the board
/// beside the chat and over the whole window, the pane alone, one frame alone, and a frame in use.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardPictureTests
{
    private static readonly string[] Samples = ["home.html", "phone.html", "settings.html", "pricing.html", "mark.svg"];

    /// <summary>Ctrl and Shift held, as DevTools counts them.</summary>
    private const int CtrlShift = 2 | 8;

    /// <summary>
    /// Whether the fitted board leaves room: every frame and label at least 48 pixels inside the pane, and no frame closer than a label's
    /// height (22 pixels) above the label of a frame under it.
    /// </summary>
    private const string Roomy = """
        (() => {
          const boxes = (selector) => [...document.querySelectorAll(selector)].map((e) => e.getBoundingClientRect()).filter((r) => r.width > 0);
          const frames = boxes('.frame');
          const labels = boxes('.label');
          const inside = [...frames, ...labels].every((r) => r.left >= 48 && r.top >= 48 && r.right <= innerWidth - 48 && r.bottom <= innerHeight - 48);
          const clear = frames.every((f) => labels.every((l) => l.left >= f.right || l.right <= f.left || l.bottom <= f.top || l.top - f.bottom >= 22));
          return inside && clear;
        })()
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "board");

    [Fact]
    public async Task The_owner_opens_the_board_of_five_mockups_with_one_click_and_tries_one_in_place()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(Ag1.Testing.Models.ModelScript.Say(
            "I drew five mockups in mockups/: the home page, the phone screen, the notification settings, the pricing page and the mark. Open the board to compare them side by side.")));
        string mockups = Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(session), "mockups")).FullName;
        foreach (string sample in Samples)
        {
            File.Copy(Path.Combine(RepositoryPaths.Root, "fixtures", "mockups", sample), Path.Combine(mockups, sample));
        }

        await host.PromptAsync(session, "Draft the Harbor screens as mockups so that I can compare them.");
        BoardApp.Window(host.Options.DataDirectory, 1840, 1080);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // The top bar offers the board of the chat's mockups, with how many there are; one click opens it in the pane.
        Element offer = await app.ElementAsync("preview.board.open", Ct);
        Assert.Equal("Open the mockup board", offer.Name);
        offer.Invoke();
        var hand = new BoardHand(host.Options.DataDirectory);
        await hand.UntilAsync("document.querySelectorAll('.frame iframe.shown').length === 5", "five frames loaded");
        await hand.RestAsync();

        // Each frame has the size its file asks for: the default for a page that says none, the meta's, and the SVG's own.
        string sizes = await hand.EvaluateAsync("[...document.querySelectorAll('.frame')].map((f) => f.dataset.file + ' ' + f.style.width + ' ' + f.style.height).sort().join('; ')");
        Assert.Equal("\"home.html 1280px 800px; mark.svg 420px 420px; phone.html 390px 844px; pricing.html 1280px 720px; settings.html 880px 620px\"", sizes);
        Assert.Contains(await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.title", StringComparison.Ordinal)), "the pane's heading", Ct), static element => string.Equals(element.AutomationId, "preview.title", StringComparison.Ordinal) && string.Equals(element.Name, "mockups/", StringComparison.Ordinal));

        Keep(app, "board-final-beside");
        int beside = int.Parse(await hand.EvaluateAsync("innerWidth"), System.Globalization.CultureInfo.InvariantCulture);
        string whole = "innerWidth > " + (beside * 9 / 5).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // One control in the pane's header gives the board the whole window, fitted again with room around the frames and their labels.
        Element wide = await app.ElementAsync("preview.wide", Ct);
        Assert.Equal("Use the whole window", wide.Name);
        wide.Invoke();
        await hand.UntilAsync(whole, "the whole window");
        await hand.RestAsync();
        Assert.Equal("true", await hand.EvaluateAsync(Roomy));
        _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.wide", StringComparison.Ordinal) && string.Equals(element.Name, "Give the chat back", StringComparison.Ordinal)), "the way back to the chat", Ct);
        Keep(app, "board-final");
        await hand.ShotAsync(Path.Combine(Pictures, "board-final-pane.png"));
        await WideKeyAndKeptAsync(app, hand, session, beside);
        await hand.RestAsync();

        // One frame alone, in the proportions it was drawn for: the phone's 390 by 844, as large as the pane shows it whole.
        string phone = Path.Combine(Pictures, "board-frame-phone.png");
        await hand.FrameShotAsync(phone, "phone.html");
        (int shotWidth, int shotHeight) = PngSize(phone);
        Assert.InRange((double)shotWidth / shotHeight, (390.0 / 844) - 0.01, (390.0 / 844) + 0.01);
        Assert.True(shotWidth >= 300, $"The frame's picture is {shotWidth} wide.");

        // F brings the selected frame close; a double click then lets the pointer into it: its label says so, and its ring takes the try colour.
        (double x, double y, double width, double height) = await hand.FrameAsync("settings.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.KeyAsync("f", "KeyF", 0x46, "f");
        await hand.RestAsync();
        (x, y, width, height) = await hand.FrameAsync("settings.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2), count: 2);
        await hand.UntilAsync("document.querySelector('.label.using .mode') && document.querySelector('.label.using .mode').textContent === 'Trying it · Esc to stop'", "the frame in use");
        await hand.UntilAsync("!document.getElementById('ring').hidden && document.getElementById('ring').classList.contains('using')", "the ring of the frame in use");
        Keep(app, "board-use");
    }

    /// <summary>
    /// Ctrl+Shift+E on the board gives the chat back as it was and takes the whole window again; the choice is kept for the workspace, so
    /// the board opened again after Close opens over the whole window.
    /// </summary>
    private static async Task WideKeyAndKeptAsync(DesktopApp app, BoardHand hand, string session, int beside)
    {
        string whole = "innerWidth > " + (beside * 9 / 5).ToString(System.Globalization.CultureInfo.InvariantCulture);
        (double x, double y, double width, double height) = await hand.FrameAsync("home.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.KeyAsync("E", "KeyE", 0x45, modifiers: CtrlShift);
        await hand.UntilAsync("innerWidth <= " + (beside + 2).ToString(System.Globalization.CultureInfo.InvariantCulture), "the pane beside the chat again");
        _ = await app.UntilAsync(static shown => shown.Any(static element => element.Name.StartsWith("Draft the Harbor screens", StringComparison.Ordinal)), "the chat as it was", Ct);
        await hand.KeyAsync("E", "KeyE", 0x45, modifiers: CtrlShift);
        await hand.UntilAsync(whole, "the whole window again");

        (await app.ElementAsync("preview.close", Ct)).Invoke();
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("preview.board.open", Ct)).Invoke();
        await hand.UntilAsync("document.querySelectorAll('.frame iframe.shown').length === 5 && " + whole, "the board opened again over the whole window");
    }

    private static (int Width, int Height) PngSize(string path)
    {
        byte[] head = File.ReadAllBytes(path).AsSpan(16, 8).ToArray();
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(4)));
    }

    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
