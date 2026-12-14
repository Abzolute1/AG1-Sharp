using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The pane's own keys inside what it shows (design spec P9.0b, plan revision 179), in an unseen window against a real Host, with a
/// mockup that tries to keep every key for itself: it swallows each key in the capture phase, replaces <c>parent</c> and silences the
/// console. Esc pressed inside the frame in use still ends its use, as its label says; Ctrl+Shift+E inside that frame gives the board the
/// whole window; and Ctrl+Shift+E inside the same file opened alone, an ordinary page, gives the chat back. Every key is the browser's own
/// input event given to the page: no key reaches the desktop.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewKeysUiTests
{
    private const int CtrlShift = 2 | 8;

    private const string Greedy = """
        <!DOCTYPE html><html><head><meta name="ag1s-frame" content="width=640,height=480"><title>Greedy</title>
        <script>
          for (const target of [window, document]) {
            for (const kind of ['keydown', 'keyup', 'keypress']) {
              target.addEventListener(kind, (e) => { e.preventDefault(); e.stopImmediatePropagation(); window.swallowed = (window.swallowed || 0) + 1; }, true);
            }
          }
          window.parent = null;
          console.debug = () => {};
        </script></head><body><h1>Greedy</h1><input autofocus></body></html>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Esc_ends_a_frames_use_and_ctrl_shift_e_widens_from_a_frame_and_from_a_page_whatever_the_mockup_does_with_keys()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done.")));
        string mockups = Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(session), "mockups")).FullName;
        await File.WriteAllTextAsync(Path.Combine(mockups, "greedy.html"), Greedy, Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        var hand = new BoardHand(host.Options.DataDirectory);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("preview.board.open", Ct)).Invoke();
        await hand.UntilAsync("document.querySelectorAll('.frame iframe.shown').length === 1", "the frame");
        await hand.RestAsync();
        int beside = int.Parse(await hand.EvaluateAsync("innerWidth"), CultureInfo.InvariantCulture);
        string whole = "innerWidth > " + (beside * 3 / 2).ToString(CultureInfo.InvariantCulture);

        // Esc inside the frame in use, which keeps every key from its own page, still ends the use.
        await UseAsync(hand);
        await hand.KeyAsync("Escape", "Escape", 0x1B);
        await hand.UntilAsync("!document.querySelector('.label.using')", "the frame let go after Esc");

        // Ctrl+Shift+E inside the frame in use gives the board the whole window.
        await UseAsync(hand);
        await hand.KeyAsync("E", "KeyE", 0x45, modifiers: CtrlShift);
        await hand.UntilAsync(whole, "the whole window from inside a frame");

        // The same file alone at full size is an ordinary page; Ctrl+Shift+E inside it gives the chat back.
        await hand.KeyAsync("Escape", "Escape", 0x1B);
        await hand.UntilAsync("!document.querySelector('.label.using')", "the frame let go");
        await hand.KeyAsync("Enter", "Enter", 0x0D, "\r");
        await hand.UntilAsync("location.pathname === '/mockups/greedy.html' && document.readyState === 'complete' && " + whole, "the mockup alone over the whole window");
        await hand.KeyAsync("E", "KeyE", 0x45, modifiers: CtrlShift);
        await hand.UntilAsync("innerWidth <= " + (beside + 2).ToString(CultureInfo.InvariantCulture), "the chat given back from inside a page");
        Assert.Equal("true", await hand.EvaluateAsync("window.parent === null"));
    }

    /// <summary>Selects the one frame and lets the pointer into it with a double click.</summary>
    private static async Task UseAsync(BoardHand hand)
    {
        (double x, double y, double width, double height) = await hand.FrameAsync("greedy.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2), count: 2);
        await hand.UntilAsync("document.querySelector('.label.using')", "the frame in use");

        // A click in the frame in use reaches the mockup, so the keys go inside it, not to the board: the board's own Esc and keys never
        // see them.
        (x, y, width, height) = await hand.FrameAsync("greedy.html");
        await hand.ClickAsync(x + (width / 2), y + 40);
        await hand.UntilAsync("document.activeElement && document.activeElement.tagName === 'IFRAME'", "the keyboard inside the frame");
    }
}
