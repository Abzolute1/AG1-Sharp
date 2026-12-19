using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The preview end to end (design spec P9.0, plan revision 167), in an unseen window against a real Host: a scripted model writes a
/// page with a script error, opens it in the app's pane, reads the error from the console, repairs the file, reloads, and reads a clean
/// console and the expected text; then, in a small game whose Enter key does nothing because its start sets the playing state and then
/// calls the reset to the title, a script presses Enter and shows the game stuck, and after the fix it plays and draws. A page that goes to
/// another site stays where it is and says so; a picture it asks of an address in this computer's network is refused, and the journal
/// keeps the refusal in the operation that read it.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewUiTests
{
    private const string Broken = "<!DOCTYPE html><html><head><title>Hello</title></head><body><h1>Hello from the folder</h1><p id=\"status\">Loading</p>"
        + "<script>documnt.getElementById('status').textContent = 'Ready';</script></body></html>";

    private const string GameStuck = """
        var GAME = { state: 'title', frames: 0 };
        GAME.reset = function () { GAME.frames = 0; GAME.state = 'title'; };
        GAME.start = function () { GAME.state = 'playing'; GAME.reset(); };
        function show() { document.getElementById('status').textContent = GAME.state === 'playing' ? 'Playing' : 'Press Enter to start'; }
        document.addEventListener('keydown', function (e) { if (e.key === 'Enter' && GAME.state === 'title') { GAME.start(); } show(); });
        function draw() {
          var g = document.getElementById('board').getContext('2d');
          g.fillStyle = '#000000'; g.fillRect(0, 0, 320, 240);
          if (GAME.state === 'playing') { g.fillStyle = '#ffffff'; g.fillRect(140, 100, 40, 40); GAME.frames++; }
          requestAnimationFrame(draw);
        }
        requestAnimationFrame(draw);
        """;

    private const string GamePage = "<!DOCTYPE html><html><head><title>Little game</title></head><body><p id=\"status\">Press Enter to start</p>"
        + "<canvas id=\"board\" width=\"320\" height=\"240\"></canvas><button id=\"count\" onclick=\"this.textContent = 'Count ' + (++window.pressed)\">Count 0</button>"
        + "<script>window.pressed = 0;</script><script src=\"game.js\"></script></body></html>";

    private const string PressEnter = "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));\n"
        + "await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));\nreturn { state: GAME.state };";

    private const string GoAway = "location.href = 'https://example.org/';\nawait new Promise((done) => setTimeout(done, 500));\nreturn location.host;";

    // An address written out, which the pane refuses at once, and a name only the Host can judge, which waits in the browser for its answer.
    private const string Nearby = "const load = (address) => new Promise((answer) => { const picture = new Image();"
        + " picture.onload = () => answer('loaded'); picture.onerror = () => answer('refused'); setTimeout(() => answer('waiting'), 5000); picture.src = address; });\n"
        + "const outcomes = await Promise.all([load('https://192.168.1.10/pixel.png'), load('https://cdn.test/lib.png')]);\nreturn outcomes.join(' ');";

    private static string Fixed => Broken.Replace("documnt", "document", StringComparison.Ordinal);

    private static string GamePlays => GameStuck.Replace("GAME.state = 'playing'; GAME.reset();", "GAME.reset(); GAME.state = 'playing';", StringComparison.Ordinal);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_finds_a_pages_error_and_a_stuck_game_in_the_preview_repairs_both_and_sees_them_work()
    {
        // The owner's app shows previews; unseen, it is the owner through the isolated Host's verifier, as for a person (OwnerApp).
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);

        // A session is offered the preview when it is loaded while the app's pane is attached.
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(Transcript());
        string folder = host.WorkspaceOf(session);
        _ = Directory.CreateDirectory(Path.Combine(folder, "game"));
        await File.WriteAllTextAsync(Path.Combine(folder, "game", "index.html"), GamePage, Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "game", "game.js"), GameStuck, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        await host.ApproveEverythingAsync();
        await host.PromptAsync(session, "Build the page, then check the game.");

        TestClient owner = await host.OwnerClientAsync();
        async Task<string> ResultAsync(string call)
        {
            CallResultBody body = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), call));
            if (body.IsError == true)
            {
                return "failed: " + body.Detail;
            }

            using JsonDocument data = JsonDocument.Parse(body.Text);
            return data.RootElement.GetProperty("text").GetString()!;
        }

        // 1. The error, read from the console; repaired, reloaded, a clean console and the page's own words.
        string opened = await ResultAsync("c2");
        Assert.True(opened.StartsWith("Opened hello.html. The console has 1 error and 0 warnings; read them with console.", StringComparison.Ordinal), await ResultAsync("c3") + "\n" + opened.Split('\n')[0]);
        Assert.Contains("[error] ReferenceError: documnt is not defined", await ResultAsync("c3"), StringComparison.Ordinal);
        string reloaded = await ResultAsync("c5");
        Assert.StartsWith("Reloaded hello.html. The console has no errors or warnings.", reloaded, StringComparison.Ordinal);
        Assert.Contains("Hello from the folder", reloaded, StringComparison.Ordinal);
        Assert.Contains("Ready", reloaded, StringComparison.Ordinal);
        Assert.Equal("No console messages since the last read.", await ResultAsync("c6"));

        await TheGamePlaysAsync(ResultAsync);
        await NothingLeavesAsync(host, app, ResultAsync);

        // Opening the game after hello.html replaces the single-page heading with tabs.
        // Check both the game's actual title and that this is the page being shown.
        Element game = await app.Uia.UntilAsync(
            () => Element.Find(app.Uia, app.Window, "preview.tab.game/index.html") is { Name: "Little game, shown" } current ? current : null,
            TimeSpan.FromSeconds(30),
            "the selected game tab and title",
            Ct);
        Assert.Equal("Shown", Element.Text(game.Native.CurrentItemStatus));

        // 6. The user presses the page's button in the pane (through UI Automation's Invoke: no pointer moves); the model's next read sees it.
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Count 0", StringComparison.Ordinal)), "the page's button", Ct);
        shown.First(static element => string.Equals(element.Name, "Count 0", StringComparison.Ordinal)).Invoke();
        _ = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Count 1", StringComparison.Ordinal)), "the pressed button", Ct);
        await host.PromptAsync(session, "What does the page show now?");
        Assert.Contains("Count 1", await ResultAsync("c18"), StringComparison.Ordinal);
    }

    private static async Task TheGamePlaysAsync(Func<string, Task<string>> result)
    {
        // 2. The game: Enter leaves it on its title; after the fix it plays, and its canvas shows the square drawn.
        Assert.Equal("""{"state":"title"}""", await result("c8"));
        Assert.Contains("Press Enter to start", await result("c9"), StringComparison.Ordinal);
        Assert.Equal("""{"state":"playing"}""", await result("c12"));
        string playing = await result("c13");
        Assert.Contains("Playing", playing, StringComparison.Ordinal);
        Assert.Contains("Canvas #board 320x240", playing, StringComparison.Ordinal);

        // The box is read from a copy at most 160 pixels a side, so its edges are as near as that copy's pixels: within 4 of the square's.
        System.Text.RegularExpressions.Match box = System.Text.RegularExpressions.Regex.Match(playing, @"drawing fills (?<x0>\d+),(?<y0>\d+) to (?<x1>\d+),(?<y1>\d+)", System.Text.RegularExpressions.RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1));
        Assert.True(box.Success, playing);
        int[] edges = [.. ((string[])["x0", "y0", "x1", "y1"]).Select(name => int.Parse(box.Groups[name].Value, System.Globalization.CultureInfo.InvariantCulture))];
        Assert.All(edges.Zip([140, 100, 180, 140]), static pair => Assert.InRange(pair.First, pair.Second - 4, pair.Second + 4));
    }

    private static async Task NothingLeavesAsync(DesktopHost host, DesktopApp app, Func<string, Task<string>> result)
    {
        // 3. Going to another site: the page stays, and the pane and the console say so in one line.
        Assert.StartsWith("127.0.0.1:", await result("c14"), StringComparison.Ordinal);
        Assert.Contains("[preview] The page tried to open example.org.", await result("c15"), StringComparison.Ordinal);

        // 4. An address of this computer's network: refused before it is sent, listed with why, and journaled in its operation.
        string errors = Path.Combine(host.Options.DataDirectory, "desktop", "errors.log");
        Assert.True(string.Equals(await result("c16"), "refused refused", StringComparison.Ordinal), "c16: " + await result("c16") + "\nc17: " + await result("c17") + "\nerrors: " + (File.Exists(errors) ? await File.ReadAllTextAsync(errors, Ct) : "(none)"));
        string requests = await result("c17");
        Assert.Contains("[GET refused] https://192.168.1.10/pixel.png (192.168.1.10 is on this computer or its network)", requests, StringComparison.Ordinal);
        Assert.Contains("[GET refused] https://cdn.test/lib.png (cdn.test is on this computer or its network)", requests, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await EventsAsync(host);
        foreach (string address in (string[])["192.168.1.10", "cdn.test"])
        {
            EgressRequested asked = Assert.Single(events.OfType<EgressRequested>(), request => string.Equals(request.Origin, "https://" + address, StringComparison.Ordinal));
            Assert.Contains(new EgressDenied(asked.OperationId, asked.RequestSeq, PreviewReasons.PrivateAddress, address), events.OfType<EgressDenied>());
        }

        Assert.Contains(events.OfType<EgressDenied>(), static denied => string.Equals(denied.Reason, PreviewReasons.NavigationAway, StringComparison.Ordinal));
        Assert.Contains(events.OfType<SessionTainted>(), static tainted => tainted.Source.StartsWith("web:http://127.0.0.1:", StringComparison.Ordinal));

        // The pane said in one line that the page tried to leave.
        Assert.Contains(await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "preview.notice", StringComparison.Ordinal)), "the preview's notice", Ct), static element => element.Name.StartsWith("The page tried to open example.org.", StringComparison.Ordinal));
    }

    /// <summary>The scripted model: the page, its error and repair; the game, its stuck start and fix; a site elsewhere and an address nearby.</summary>
    private static string Transcript() => DesktopHost.Script(
        Call("c1", "write", Json(("path", "hello.html"), ("content", Broken), ("expectedSha256", "absent"))),
        Call("c2", "preview", Json(("action", "open"), ("target", "hello.html"))),
        Call("c3", "preview", Json(("action", "console"))),
        Call("c4", "write", Json(("path", "hello.html"), ("content", Fixed), ("expectedSha256", Sha(Broken)))),
        Call("c5", "preview", Json(("action", "reload"))),
        Call("c6", "preview", Json(("action", "console"))),
        Call("c7", "preview", Json(("action", "open"), ("target", "game/index.html"))),
        Call("c8", "preview", Json(("action", "script"), ("code", PressEnter))),
        Call("c9", "preview", Json(("action", "text"))),
        Call("c10", "write", Json(("path", "game/game.js"), ("content", GamePlays), ("expectedSha256", Sha(GameStuck)))),
        Call("c11", "preview", Json(("action", "reload"))),
        Call("c12", "preview", Json(("action", "script"), ("code", PressEnter))),
        Call("c13", "preview", Json(("action", "text"))),
        Call("c14", "preview", Json(("action", "script"), ("code", GoAway))),
        Call("c15", "preview", Json(("action", "console"))),
        Call("c16", "preview", Json(("action", "script"), ("code", Nearby))),
        Call("c17", "preview", Json(("action", "requests"))),
        ModelScript.Say("Both work now."),
        Call("c18", "preview", Json(("action", "text"))),
        ModelScript.Say("The button shows one press."));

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

    private static async Task<IReadOnlyList<EventPayload>> EventsAsync(DesktopHost host)
    {
        await using JournalReader reader = SqliteJournal.OpenReader(host.Options.JournalDirectory);
        var all = new List<EventPayload>();
        long next = 1;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadAsync(new Seq(next), JournalReader.MaxPageSize, Ct);
            all.AddRange(page.Select(static one => EventRegistry.Decode(one.Type, one.SchemaVersion, one.Payload.Span)));
            if (page.Count < JournalReader.MaxPageSize)
            {
                return all;
            }

            next = page[^1].Seq.Value + 1;
        }
    }
}
