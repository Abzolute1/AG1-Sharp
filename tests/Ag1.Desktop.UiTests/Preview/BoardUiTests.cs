using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The mockup board as a model meets it (design spec P9.0b, plan revision 177), in an unseen window against a real Host: a scripted
/// model writes three mockups, one of them with a script error, opens the folder as a board and reads it, each frame and the error in
/// its own frame; it rewrites the second while the owner has zoomed, panned and selected, and only that frame loads again (the other two
/// are the same documents, which the model's own marks in them show); and a mockup's script tries everything a page must not do on the
/// board, and nothing of it happens. Acceptance points 1, 2, 5 and 6 of the board's brief.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardUiTests
{
    private const string Home = "<!DOCTYPE html><html><head><title>Home</title></head><body><h1>Home v1</h1><p>Three cards and a chart.</p></body></html>";

    private const string Phone = "<!DOCTYPE html><html><head><meta name=\"ag1s-frame\" content=\"width=390,height=844\"><title>Phone</title></head>"
        + "<body><h1>Phone v1</h1><p>One list.</p></body></html>";

    private const string Card = "<!DOCTYPE html><html><head><meta name=\"ag1s-frame\" content=\"width=640,height=480\"><title>Card</title></head>"
        + "<body><h1>Card v1</h1><script>documnt.title = 'Card';</script></body></html>";

    private const string Mark = "window.kept = document.title; return location.pathname;";

    private const string Marked = "return window.kept ?? null;";

    // A mockup's script tries the board, a sibling, the desktop, the pane and the network; it reports what it could do.
    private const string Escape = """
        const out = {};
        try { out.board = parent.document.title; } catch (e) { out.board = 'blocked'; }
        out.sibling = 'none';
        for (let i = 0; i < parent.frames.length; i++) {
          if (parent.frames[i] === window) continue;
          try { out.sibling = parent.frames[i].document.title; } catch (e) { out.sibling = 'blocked'; }
          break;
        }
        const state = { type: 'state', view: { x: 0, y: 0, zoom: 3 }, selected: null, frames: [] };
        try { window.chrome.webview.postMessage(state); out.desktop = 'sent'; } catch (e) { out.desktop = 'no way'; }
        parent.postMessage(state, '*');
        parent.postMessage('ag1s:escape', '*');
        try { top.location.href = 'https://example.org/'; } catch (e) { }
        const load = (address) => new Promise((answer) => { const picture = new Image();
          picture.onload = () => answer('loaded'); picture.onerror = () => answer('refused'); setTimeout(() => answer('waiting'), 5000); picture.src = address; });
        out.reach = (await Promise.all([load('https://192.168.1.10/pixel.png'), load('https://cdn.test/lib.png')])).join(' ');
        await new Promise((done) => setTimeout(done, 600));
        return { board: out.board, sibling: out.sibling, reach: out.reach };
        """;

    private const string GoAway = "location.href = 'https://example.org/';\nawait new Promise((done) => setTimeout(done, 500));\nreturn [location.pathname, window.kept ?? null];";

    private static string PhoneDenser => Phone.Replace("Phone v1</h1><p>One list.", "Phone v2</h1><p>Two lists, denser.", StringComparison.Ordinal);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_draws_three_mockups_reads_each_frame_rewrites_one_and_a_mockup_cannot_leave_its_frame()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(Transcript());
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await host.ApproveEverythingAsync();
        TestClient owner = await host.OwnerClientAsync();
        var hand = new BoardHand(host.Options.DataDirectory);

        // 1. Three mockups, opened as a board: three frames, each with its file, its size and its content; 5. the script error is read in
        // its own frame, and the other two have none.
        await host.PromptAsync(session, "Draw three takes on the app as mockups.");
        string opened = await ResultAsync(owner, session, "c4");
        Assert.StartsWith("Opened the board of mockups/. The console has 1 error and 0 warnings; read them with console.", opened, StringComparison.Ordinal);
        Assert.Contains("Board of mockups/: 3 mockups", opened, StringComparison.Ordinal);
        Assert.Contains("card.html \"Card\" 640x480, loaded, 1 console error", opened, StringComparison.Ordinal);
        Assert.Contains("home.html \"Home\" 1280x800, loaded, no console errors", opened, StringComparison.Ordinal);
        Assert.Contains("phone.html \"Phone\" 390x844, loaded, no console errors", opened, StringComparison.Ordinal);
        Assert.Contains("Home v1", await ResultAsync(owner, session, "c5"), StringComparison.Ordinal);
        Assert.Contains("Phone v1", await ResultAsync(owner, session, "c6"), StringComparison.Ordinal);
        Assert.Contains("Card v1", await ResultAsync(owner, session, "c7"), StringComparison.Ordinal);
        Assert.StartsWith("[error in card.html] ReferenceError: documnt is not defined", await ResultAsync(owner, session, "c8"), StringComparison.Ordinal);
        Assert.Equal("No console messages from home.html since the last read.", await ResultAsync(owner, session, "c9"));
        Assert.Equal("No console messages from phone.html since the last read.", await ResultAsync(owner, session, "c10"));
        Assert.Equal("/mockups/home.html", await ResultAsync(owner, session, "c11"));
        Assert.Equal("/mockups/card.html", await ResultAsync(owner, session, "c12"));

        // A frame's read takes its lines from the board's console too, so nothing is read twice; and the board itself added none.
        Assert.Equal("No console messages since the last read.", await ResultAsync(owner, session, "c12a"));
        Assert.Equal(
            "[\"card.html 640px 480px\",\"home.html 1280px 800px\",\"phone.html 390px 844px\"]",
            await hand.EvaluateAsync("[...document.querySelectorAll('.frame')].map((f) => f.dataset.file + ' ' + f.style.width + ' ' + f.style.height).sort()"));

        // The owner selects the home page, zooms toward a point and pans; the frames' documents are marked from the board's side too.
        await hand.RestAsync();
        (double x, double y, double width, double height) = await hand.FrameAsync("home.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.WheelAsync(x + (width / 2), y + (height / 2), 0, -240, ctrl: true);
        await hand.WheelAsync(300, 300, 120, 80);
        await hand.RestAsync();
        _ = await hand.EvaluateAsync("document.querySelectorAll('.frame iframe').forEach((frame) => { frame.dataset.before = '1'; })");
        string before = await ViewAsync(hand);
        Assert.Contains("\"selected\":\"home.html\"", before, StringComparison.Ordinal);

        // 2. The model rewrites the second mockup: only its frame loads a new document, soon and with no blank moment; the others are the
        // documents they were, and the view and the selection stay.
        await host.PromptAsync(session, "Make the phone screen denser.");
        long written = TimeProvider.System.GetTimestamp();
        await hand.UntilAsync(
            "(() => { const all = document.querySelectorAll('.frame[data-file=\"phone.html\"] iframe'); return all.length === 1 && !all[0].dataset.before && all[0].classList.contains('shown'); })()",
            "the phone's new document",
            TimeSpan.FromSeconds(10));
        TimeSpan reloaded = TimeProvider.System.GetElapsedTime(written);
        Assert.True(reloaded < TimeSpan.FromSeconds(3), $"The rewritten frame took {reloaded.TotalMilliseconds:F0} ms to show.");
        Directory.CreateDirectory(Path.Combine(RepositoryPaths.Root, "artifacts", "board"));
        await File.WriteAllTextAsync(Path.Combine(RepositoryPaths.Root, "artifacts", "board", "reload-time.txt"), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"From the end of the model's turn to the rewritten frame shown: {reloaded.TotalMilliseconds:F0} ms\n"), Ct);
        await hand.RestAsync();
        Assert.Equal("[\"card.html\",\"home.html\"]", await hand.EvaluateAsync("[...document.querySelectorAll('.frame iframe')].filter((frame) => frame.dataset.before).map((frame) => frame.closest('.frame').dataset.file).sort()"));
        Assert.Equal(before, await ViewAsync(hand));
        string layout = await KeptLayoutAsync(host);

        await host.PromptAsync(session, "Check them all.");
        Assert.Equal("Home", await ResultAsync(owner, session, "c14"));
        Assert.Equal("Card", await ResultAsync(owner, session, "c15"));
        Assert.Contains("Phone v2", await ResultAsync(owner, session, "c16"), StringComparison.Ordinal);
        Assert.Equal("null", await ResultAsync(owner, session, "c17"));
        await NothingLeavesAsync(host, owner, session, hand, before, layout);
    }

    private static async Task NothingLeavesAsync(DesktopHost host, TestClient owner, string session, BoardHand hand, string before, string layout)
    {
        // 6. A mockup's script reaches neither the board nor its sibling, cannot tell the desktop where frames lie, cannot take the pane
        // away, and its requests to this computer's network are refused and listed with why. Sending its own frame to another site is
        // stopped, said in the console, and the model is told its read was lost; the board shows the mockup's file again.
        Assert.Equal("""{"board":"blocked","reach":"refused refused","sibling":"blocked"}""", await ResultAsync(owner, session, "c18"));
        string requests = await ResultAsync(owner, session, "c19");
        Assert.Contains("[GET refused] https://192.168.1.10/pixel.png (192.168.1.10 is on this computer or its network)", requests, StringComparison.Ordinal);
        Assert.Contains("[GET refused] https://cdn.test/lib.png (cdn.test is on this computer or its network)", requests, StringComparison.Ordinal);
        Assert.Contains("The frame card.html left its document while it was read, so nothing came back.", await ResultAsync(owner, session, "c20"), StringComparison.Ordinal);
        string console = await ResultAsync(owner, session, "c21");
        Assert.Contains("[preview] The page tried to open example.org.", console, StringComparison.Ordinal);
        Assert.Contains("'allow-top-navigation'", console, StringComparison.Ordinal);
        Assert.DoesNotContain(requests, "example.org", StringComparison.Ordinal);
        await hand.UntilAsync(
            "(() => { const all = document.querySelectorAll('.frame[data-file=\"card.html\"] iframe'); return all.length === 1 && !all[0].dataset.before && all[0].classList.contains('shown'); })()",
            "the card shown from its file again");
        Assert.Equal("true", await hand.EvaluateAsync("location.pathname === '/.ag1s/board/mockups/' && document.querySelectorAll('.frame').length === 3"));
        Assert.Equal(before, await ViewAsync(hand));
        Assert.Equal(layout, await KeptLayoutAsync(host));
        await host.PromptAsync(session, "Read the card again.");
        Assert.Contains("Card v1", await ResultAsync(owner, session, "c22"), StringComparison.Ordinal);
        Assert.Equal("null", await ResultAsync(owner, session, "c23"));
    }

    /// <summary>The scripted model: three mockups and the board; a rewrite of the second; the reads that prove it; a mockup that tries to leave.</summary>
    private static string Transcript() => DesktopHost.Script(
        Call("c1", "write", Json(("path", "mockups/home.html"), ("content", Home), ("expectedSha256", "absent"))),
        Call("c2", "write", Json(("path", "mockups/phone.html"), ("content", Phone), ("expectedSha256", "absent"))),
        Call("c3", "write", Json(("path", "mockups/card.html"), ("content", Card), ("expectedSha256", "absent"))),
        Call("c4", "preview", Json(("action", "open"), ("target", "mockups/"))),
        Call("c5", "preview", Json(("action", "text"), ("frame", "home.html"))),
        Call("c6", "preview", Json(("action", "text"), ("frame", "phone.html"))),
        Call("c7", "preview", Json(("action", "text"), ("frame", "card.html"))),
        Call("c8", "preview", Json(("action", "console"), ("frame", "card.html"))),
        Call("c9", "preview", Json(("action", "console"), ("frame", "home.html"))),
        Call("c10", "preview", Json(("action", "console"), ("frame", "phone.html"))),
        Call("c11", "preview", Json(("action", "script"), ("frame", "home.html"), ("code", Mark))),
        Call("c12", "preview", Json(("action", "script"), ("frame", "card.html"), ("code", Mark))),
        Call("c12a", "preview", Json(("action", "console"))),
        ModelScript.Say("Three mockups are on the board."),
        Call("c13", "write", Json(("path", "mockups/phone.html"), ("content", PhoneDenser), ("expectedSha256", Sha(Phone)))),
        ModelScript.Say("The phone screen is denser."),
        Call("c14", "preview", Json(("action", "script"), ("frame", "home.html"), ("code", Marked))),
        Call("c15", "preview", Json(("action", "script"), ("frame", "card.html"), ("code", Marked))),
        Call("c16", "preview", Json(("action", "text"), ("frame", "phone.html"))),
        Call("c17", "preview", Json(("action", "script"), ("frame", "phone.html"), ("code", Marked))),
        Call("c18", "preview", Json(("action", "script"), ("frame", "card.html"), ("code", Escape))),
        Call("c19", "preview", Json(("action", "requests"))),
        Call("c20", "preview", Json(("action", "script"), ("frame", "card.html"), ("code", GoAway))),
        Call("c21", "preview", Json(("action", "console"))),
        ModelScript.Say("All three hold."),
        Call("c22", "preview", Json(("action", "text"), ("frame", "card.html"))),
        Call("c23", "preview", Json(("action", "script"), ("frame", "card.html"), ("code", Marked))),
        ModelScript.Say("The card shows its file again."));

    /// <summary>The board's view as the owner sees it: the surface's transform, the selection, and each frame's place and size.</summary>
    private static async Task<string> ViewAsync(BoardHand hand)
    {
        string view = await hand.EvaluateAsync(
            "JSON.stringify({ surface: document.getElementById('layer').style.transform, selected: (document.querySelector('.label.selected') || { dataset: {} }).dataset.file || null, "
            + "frames: [...document.querySelectorAll('.frame')].map((f) => f.dataset.file + ' ' + f.style.transform + ' ' + f.style.width + ' ' + f.style.height).sort() })");
        using JsonDocument text = JsonDocument.Parse(view);
        return text.RootElement.GetString()!;
    }

    /// <summary>The one board layout the Host keeps, once the desk has kept the last change (it keeps one shortly after a gesture ends).</summary>
    internal static async Task<string> KeptLayoutAsync(DesktopHost host)
    {
        string folder = Path.Combine(host.Options.DataDirectory, "preview-boards");
        string last = string.Empty;
        long since = TimeProvider.System.GetTimestamp();
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        while (await tick.WaitForNextTickAsync(Ct))
        {
            string now = Directory.Exists(folder) && Directory.GetFiles(folder, "*.json") is [string only] ? await File.ReadAllTextAsync(only, Ct) : string.Empty;
            if (!string.Equals(now, last, StringComparison.Ordinal))
            {
                (last, since) = (now, TimeProvider.System.GetTimestamp());
            }
            else if (now.Length > 0 && TimeProvider.System.GetElapsedTime(since) > TimeSpan.FromSeconds(1.2))
            {
                return now;
            }
        }

        return last;
    }

    private static async Task<string> ResultAsync(TestClient owner, string session, string call)
    {
        CallResultBody body = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), call));
        if (body.IsError == true)
        {
            return "failed: " + body.Detail;
        }

        using JsonDocument data = JsonDocument.Parse(body.Text);
        return data.RootElement.GetProperty("text").GetString()!;
    }

    private static IReadOnlyList<Contracts.Model.ModelEvent> Call(string id, string tool, string arguments) => ModelScript.Call((id, tool, arguments));

    private static string Json(params (string Name, string Value)[] fields)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach ((string name, string value) in fields)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
