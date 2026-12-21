using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The mockup tool as a model meets it (the owner's request of 2026-12-10), in an unseen window against a real Host: a scripted model shows
/// a mockup and the pane brings the session's board forward with its frame, and the answer the model reads next says it loaded, its size,
/// and that the user answers next; a revision with a script error loads in place as version 2 and its error is quoted, while version 1 is
/// still served; a second name sits beside it; the model reads a mockup by its name; and a mockup's script reaches neither the board nor the
/// network, and nothing in the workspace changed.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MockupUiTests
{
    private const string Home = "<div class=\"card\"><h1>Home v1</h1><p class=\"muted\">Three cards.</p><button class=\"primary\">Start</button></div>";

    private const string HomeBroken = "<div class=\"card\"><h1>Home v2</h1><p>Denser.</p></div><script>documnt.title = 'x';</script>";

    private const string Card = "<!DOCTYPE html><html><head><meta name=\"ag1s-frame\" content=\"width=640,height=480\"><title>Card</title></head><body><h1>Card</h1></body></html>";

    // A mockup's script tries the board, the desktop and the network, and reports what it could do.
    private const string Escape = """
        const out = {};
        try { out.board = parent.document.title; } catch (e) { out.board = 'blocked'; }
        try { window.chrome.webview.postMessage({ type: 'open', file: 'card.html' }); } catch (e) { }
        parent.postMessage({ type: 'state', view: { x: 0, y: 0, zoom: 3 }, selected: null, frames: [] }, '*');
        try { await fetch('https://cdn.test/x.json'); out.fetch = 'fetched'; } catch (e) { out.fetch = 'refused'; }
        try { await fetch('/index.html'); out.own = 'fetched'; } catch (e) { out.own = 'refused'; }
        await new Promise((done) => setTimeout(done, 300));
        return { board: out.board, fetch: out.fetch, own: out.own };
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_shows_a_mockup_revises_it_in_place_and_adds_another_and_a_mockup_cannot_leave_its_frame()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(Transcript());
        TestClient owner = await WithModelAsync(host, session);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);

        // A mockup call: the pane shows the session's board with one frame, and the answer the model reads next says it loaded, without
        // anyone approving anything.
        await host.PromptAsync(session, "Sketch the home screen.");
        string shown = await ResultAsync(owner, session, "c1");
        Assert.StartsWith("Showed mockup home version 1 \"Home\", 720 wide, as tall as its content, on the chat's mockup board", shown, StringComparison.Ordinal);
        Assert.Contains("It loaded with no script errors.", shown, StringComparison.Ordinal);
        Assert.EndsWith("The user sees it now and answers in their next message: stop here and let them choose.", shown, StringComparison.Ordinal);
        Assert.Equal("true", await hand.EvaluateAsync("location.pathname === '/.ag1s/mockups/" + session + "/' && document.querySelectorAll('.frame').length === 1"));
        Assert.Equal("\"home v1\"", await hand.EvaluateAsync("(() => { const l = document.querySelector('.label[data-file=\"home.html\"]'); return l.querySelector('.name').textContent + ' ' + l.querySelector('.version').textContent; })()"));
        _ = await hand.EvaluateAsync("document.querySelector('.frame[data-file=\"home.html\"] iframe').dataset.before = '1'");

        // A fragment that gave no height is drawn as tall as its content: far less than the 600 it starts at.
        await hand.UntilAsync("(() => { const h = parseFloat(document.querySelector('.frame[data-file=\"home.html\"]').style.height); return h >= 120 && h < 400; })()", "home's frame as tall as its content");

        // A revision loads in place as version 2, its error quoted; a second name sits beside it; the model reads a mockup by its name.
        await host.PromptAsync(session, "Make it denser, and add a card.");
        string revised = await ResultAsync(owner, session, "c2");
        Assert.StartsWith("Showed mockup home version 2", revised, StringComparison.Ordinal);
        Assert.Contains("It loaded with 1 script error; fix it and show it again:\n[error] ", revised, StringComparison.Ordinal);
        Assert.Contains("documnt is not defined", revised, StringComparison.Ordinal);
        string card = await ResultAsync(owner, session, "c3");
        Assert.StartsWith("Showed mockup card version 1 \"Card\", 640x480", card, StringComparison.Ordinal);
        Assert.Contains("Also on the board: home v2", card, StringComparison.Ordinal);
        Assert.Contains("Home v2", await ResultAsync(owner, session, "c4"), StringComparison.Ordinal);
        Assert.Equal("true", await hand.EvaluateAsync("(() => { const all = document.querySelectorAll('.frame[data-file=\"home.html\"] iframe'); return all.length === 1 && !all[0].dataset.before && all[0].src.endsWith('/home.html?v=2'); })()"));
        Assert.Equal(2, int.Parse(await hand.EvaluateAsync("document.querySelectorAll('.frame').length"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("\"640px 480px\"", await hand.EvaluateAsync("(() => { const s = document.querySelector('.frame[data-file=\"card.html\"]').style; return s.width + ' ' + s.height; })()"));
        Assert.Contains("Home v1", await hand.EvaluateAsync("fetch('home.html?v=1').then((r) => r.text())"), StringComparison.Ordinal);

        // A mockup's script reaches neither the board, nor the desktop, nor any network, nor the workspace's own files.
        // WebView2 lets a frame post to the desktop, which takes nothing that is not from the board's own page: the card is not opened.
        Assert.Equal("""{"board":"blocked","fetch":"refused","own":"refused"}""", await ResultAsync(owner, session, "c5"));
        Assert.Equal("true", await hand.EvaluateAsync("location.pathname === '/.ag1s/mockups/" + session + "/'"));
        Assert.Equal("[\"card.html\",\"home.html\"]", await hand.EvaluateAsync("[...document.querySelectorAll('.frame')].map((f) => f.dataset.file).sort()"));
        Assert.DoesNotContain("scale(3)", await hand.EvaluateAsync("document.getElementById('layer').style.transform"), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(host.Options.DataDirectory, "sessions", session, "mockups", "m-home", "2.html")));

        await VersionsAndCardsAsync(app, hand);
    }

    /// <summary>
    /// Version 2 is shown and version 1 stays reachable: the owner steps back to it on the label, and Approve names the version shown; each
    /// mockup has its card, whose Show brings its version forward.
    /// </summary>
    private static async Task VersionsAndCardsAsync(DesktopApp app, BoardHand hand)
    {
        const string HomeFrame = "document.querySelector('.frame[data-file=\"home.html\"] iframe')";
        const string HomeVersion = "document.querySelector('.label[data-file=\"home.html\"] .version').textContent";
        await hand.KeyAsync("0", "Digit0", 0x30, "0");
        await hand.RestAsync();
        await ClickAsync(hand, "home.html", ".name");
        await hand.UntilAsync("document.querySelector('.label[data-file=\"home.html\"]').classList.contains('selected')", "home selected");
        // Selection queues a pan for the next animation frame. Measure the label once the board has settled.
        await hand.RestAsync();
        Assert.Equal("\"v2 of 2\"", await hand.EvaluateAsync(HomeVersion));
        // The selected label starts at its own frame's left edge, so that what it offers is read as home's.
        string distance = await hand.EvaluateAsync("Math.abs(document.querySelector('.label[data-file=\"home.html\"]').getBoundingClientRect().left - document.querySelector('.frame[data-file=\"home.html\"]').getBoundingClientRect().left)");
        Assert.InRange(double.Parse(distance, System.Globalization.CultureInfo.InvariantCulture), 0, 1);
        // A folded label must still expose its primary actions and More, even on a small desktop.
        Assert.Equal("true", await hand.EvaluateAsync("""
            (() => {
                const label = document.querySelector('.label[data-file="home.html"]');
                const bounds = label.getBoundingClientRect();
                const actions = [...label.querySelectorAll('.act')].filter(button => button.offsetWidth > 0);
                return bounds.left >= 0 && bounds.right <= innerWidth + 1
                    && actions.some(button => button.classList.contains('approve'))
                    && actions.some(button => button.classList.contains('ask'))
                    && actions.some(button => button.classList.contains(label.classList.contains('folded') ? 'more' : 'keep'))
                    && actions.every(button => button.getBoundingClientRect().right <= bounds.right + 1);
            })()
            """));

        // Its actions: Approve first, then Ask for changes, Try, Open and Save. Save is not pressed here: it opens Windows' own save dialog.
        Assert.Equal("[\"Approve\",\"Ask for changes\",\"Try\",\"Open\",\"Save\"]", await hand.EvaluateAsync("[...document.querySelectorAll('.label[data-file=\"home.html\"] .act:not(.step):not(.more)')].map((b) => b.textContent)"));
        Assert.Equal("true", await hand.EvaluateAsync("document.querySelector('.label[data-file=\"home.html\"] .forward').hidden"));
        const string HomeTitle = "document.querySelector('.label[data-file=\"home.html\"] .title').textContent";
        Assert.Equal("\"Home, denser\"", await hand.EvaluateAsync(HomeTitle));
        await ClickAsync(hand, "home.html", ".act.back");
        await hand.UntilAsync(HomeFrame + ".src.endsWith('/home.html?v=1') && " + HomeVersion + " === 'v1 of 2'", "version 1 in home's frame");
        // The label names the version shown by that version's own title: version 1's, Home, is its name again, so no title is added.
        Assert.Equal("\"\"", await hand.EvaluateAsync(HomeTitle));
        Assert.Contains("Home v1", await hand.EvaluateAsync("fetch(" + HomeFrame + ".getAttribute('src')).then((r) => r.text())"), StringComparison.Ordinal);
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Two mockups are on the board.", StringComparison.Ordinal)), "the end of the model's turn", Ct);
        await ClickAsync(hand, "home.html", ".act.approve");
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Approved: mockup home, version 1.", StringComparison.Ordinal) && element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal)), "the approval of version 1 sent", Ct);
        // Each mockup shown has its card in the conversation, after the step that showed it; the card of home's version 2 brings it forward
        // over the version 1 the owner stepped back to. (The first turn's card has scrolled out of view.)
        const string HomeCard = "Mockup Home, denser: home · version 2 · 720 wide";
        IReadOnlyList<Element> cards = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, HomeCard, StringComparison.Ordinal)), "home's card", Ct);
        Element homeCard = cards.Single(static element => string.Equals(element.Name, HomeCard, StringComparison.Ordinal));
        Assert.StartsWith("conversation.mockup.", homeCard.AutomationId, StringComparison.Ordinal);
        Assert.Contains(cards, static element => string.Equals(element.Name, "Mockup Card: card · version 1 · 640x480", StringComparison.Ordinal));
        cards.Single(element => string.Equals(element.AutomationId, homeCard.AutomationId + ".show", StringComparison.Ordinal)).Invoke();
        await hand.UntilAsync(HomeFrame + ".src.endsWith('/home.html?v=2') && " + HomeVersion + " === 'v2 of 2'", "version 2 brought forward by its card");

        // The label steps back and forth again.
        await ClickAsync(hand, "home.html", ".act.back");
        await hand.UntilAsync(HomeVersion + " === 'v1 of 2'", "version 1 in home's frame again");
        await ClickAsync(hand, "home.html", ".act.forward");
        await hand.UntilAsync(HomeFrame + ".src.endsWith('/home.html?v=2') && " + HomeVersion + " === 'v2 of 2'", "version 2 in home's frame again");
    }

    /// <summary>Clicks a part of a frame's label (<paramref name="part"/>, a selector such as <c>.act.approve</c>), as the owner's pointer would.</summary>
    internal static async Task ClickAsync(BoardHand hand, string file, string part)
    {
        // Showing a version changes the iframe and label before the board finishes fitting the frame.
        // Measure after the pan and zoom, then check what the pointer would actually hit.
        await hand.RestAsync();
        string box = await hand.EvaluateAsync($$"""
            (() => {
              const target = document.querySelector('.label[data-file="{{file}}"] {{part}}');
              const r = target.getBoundingClientRect();
              const x = r.left + r.width / 2;
              const y = r.top + r.height / 2;
              return [x, y, r.width, target.contains(document.elementFromPoint(x, y)) ? 1 : 0];
            })()
            """);
        using JsonDocument at = JsonDocument.Parse(box);
        double[] point = [.. at.RootElement.EnumerateArray().Select(static one => one.GetDouble())];
        Assert.True(point[2] > 0, "The " + part + " part is not drawn on " + file + "'s label.");
        Assert.Equal(1, point[3]);
        await hand.ClickAsync(point[0], point[1]);
    }

    /// <summary>The scripted model: a mockup; a revision with an error and a second mockup, and a read by name; a mockup that tries to leave.</summary>
    private static string Transcript() => DesktopHost.Script(
        Call("c1", "mockup", Json(("name", "home"), ("html", Home), ("title", "Home"))),
        ModelScript.Say("Here is the home screen."),
        Call("c2", "mockup", Json(("name", "home"), ("html", HomeBroken), ("title", "Home, denser"))),
        Call("c3", "mockup", Json(("name", "card"), ("html", Card))),
        Call("c4", "preview", Json(("action", "text"), ("frame", "home"))),
        Call("c5", "preview", Json(("action", "script"), ("frame", "card"), ("code", Escape))),
        ModelScript.Say("Two mockups are on the board."),
        ModelScript.Say("Building version 1."));

    /// <summary>The owner's client, once the chat has a model, set up as GoalUiTests does: the Desktop sends an Approve only for such a chat.</summary>
    internal static async Task<TestClient> WithModelAsync(DesktopHost host, string session)
    {
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", SessionId.Parse(session), "high"));
        return owner;
    }

    internal static async Task<string> ResultAsync(TestClient owner, string session, string call)
    {
        CallResultBody body = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), call));
        if (body.IsError == true)
        {
            return "failed: " + body.Detail;
        }

        using JsonDocument data = JsonDocument.Parse(body.Text);
        return data.RootElement.GetProperty("text").GetString()!;
    }

    internal static IReadOnlyList<Contracts.Model.ModelEvent> Call(string id, string tool, string arguments) => ModelScript.Call((id, tool, arguments));

    internal static string Json(params (string Name, string Value)[] fields)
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
}
