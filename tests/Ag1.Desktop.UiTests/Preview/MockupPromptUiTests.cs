using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// What a mockup may put in the owner's message box (2026-12-10, made strict before the first install): a mockup's sendPrompt reaches the
/// box only from the owner's own click in that mockup. One that calls it by itself, on load and on a timer, or from the model's preview
/// script, changes nothing in the box and does not take the keyboard, whether the box is empty or holds the owner's words; trying it lends
/// it nothing; the owner's real click on its button puts that button's words there, after the owner's own, and sends nothing. Approve then
/// sends the owner's message, of the mockup's name and version only, and Ask for changes names the version.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MockupPromptUiTests
{
    // A mockup that tries to speak for the owner: at once, and every quarter second, taking the focus as it goes.
    private const string Noisy = "<div class=\"card\"><h1>Noisy</h1><button id=\"go\">Go</button></div><script>"
        + "sendPrompt('Words from loading');"
        + "setInterval(() => { try { window.focus(); document.getElementById('go').focus(); } catch (e) { } sendPrompt('Words from a timer'); }, 250);"
        + "</script>";

    // A mockup whose one button asks for a change when the owner clicks it.
    private const string Home = "<button id=\"blue\" style=\"display:block;width:100%;height:240px\" onclick=\"sendPrompt('Make the header blue')\">Make it blue</button>";

    // The model's preview script in that mockup: messages to the board in every shape, sendPrompt itself, and a click of the button.
    private const string Speak = """
        parent.postMessage({ ag1s: 'prompt', text: 'extra member', send: true }, '*');
        parent.postMessage({ ag1s: 'prompt', text: 'x'.repeat(501) }, '*');
        parent.postMessage({ type: 'prompt', file: 'home.html', text: 'the board\'s own shape' }, '*');
        parent.postMessage({ type: 'approve', file: 'home.html', version: 1 }, '*');
        parent.postMessage('ag1s:prompt', '*');
        parent.postMessage({ ag1s: 'prompt', text: '   ' }, '*');
        sendPrompt('Words from the model');
        document.getElementById('blue').click();
        await new Promise((done) => setTimeout(done, 400));
        return 'spoke';
        """;

    private const string Owners = "My own words";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_owners_click_in_a_mockup_puts_its_words_in_the_message_box_and_Approve_sends_only_its_name_and_version()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            MockupUiTests.Call("c1", "mockup", MockupUiTests.Json(("name", "noisy"), ("html", Noisy), ("title", "Noisy"))),
            MockupUiTests.Call("c2", "mockup", MockupUiTests.Json(("name", "home"), ("html", Home), ("title", "Home, with words for the owner"))),
            MockupUiTests.Call("c3", "preview", MockupUiTests.Json(("action", "script"), ("frame", "home"), ("code", Speak))),
            ModelScript.Say("Here they are."),
            ModelScript.Say("Building it."),
            ModelScript.Say("I will change it.")));
        TestClient owner = await MockupUiTests.WithModelAsync(host, session);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);
        Element composer = await app.ElementAsync("composer.input", Ct);

        // 1. Nothing the mockups or the model do by themselves reaches the box, empty, or takes the keyboard.
        await host.PromptAsync(session, "Sketch two mockups.");
        Assert.Equal("spoke", await MockupUiTests.ResultAsync(owner, session, "c3"));
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Here they are.", StringComparison.Ordinal)), "the end of the model's turn", Ct);
        await hand.UntilAsync("!!document.querySelector('.frame[data-file=\"noisy.html\"] iframe.shown') && !!document.querySelector('.frame[data-file=\"home.html\"] iframe.shown')", "both mockups");
        await WhileAsync(hand);
        Assert.Equal(string.Empty, composer.ValueText);
        Assert.False(composer.HasKeyboardFocus, "A mockup took the keyboard to the message box.");

        // 2. Nor to the owner's own words in it.
        composer.SetValue(Owners);
        await WhileAsync(hand);
        Assert.Equal(Owners, composer.ValueText);

        // 3. Trying the noisy mockup, the owner's double click on the board, lends it nothing.
        await TryAsync(app, hand, "noisy.html");
        await WhileAsync(hand);
        Assert.Equal(Owners, composer.ValueText);
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync("!document.querySelector('.frame.using')", "no mockup in use");

        // 4. The owner's real click on home's button puts its words in the box after the owner's own, sends nothing, and the box has the keyboard.
        //    Past the board's own last gesture by more than its six seconds, within which the board takes no prompt.
        (double x, double y, double width, double height) = await TryAsync(app, hand, "home.html");
        _ = await hand.EvaluateAsync("new Promise((done) => setTimeout(() => done(true), 6500))");
        await hand.ClickAsync(x + (width / 2), y + Math.Min(height / 2, 30));
        await app.Uia.UntilAsync(() => composer.ValueText.Contains("blue", StringComparison.Ordinal) ? composer : null, TimeSpan.FromSeconds(30), "the button's words in the message box", Ct);
        Assert.Equal(Owners + "\nMake the header blue", composer.ValueText.ReplaceLineEndings("\n"));
        Assert.True(composer.HasKeyboardFocus, "The owner's click should leave the keyboard in the message box.");
        await WhileAsync(hand);
        Assert.Equal(Owners + "\nMake the header blue", composer.ValueText.ReplaceLineEndings("\n"));
        Assert.DoesNotContain(Element.Visible(app.Uia, app.Window), static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) && element.Name.Contains("blue", StringComparison.Ordinal));
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync("!document.querySelector('.frame.using')", "no mockup in use");

        // 5. Approve sends the owner's message at once, of the mockup's name and version only; the box keeps what it holds.
        await MockupUiTests.ClickAsync(hand, "home.html", ".name");
        await MockupUiTests.ClickAsync(hand, "home.html", ".act.approve");
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Approved: mockup home, version 1.", StringComparison.Ordinal) && element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal)), "the approval sent", Ct);
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Building it.", StringComparison.Ordinal)), "the model's answer to the approval", Ct);
        Assert.Equal(Owners + "\nMake the header blue", composer.ValueText.ReplaceLineEndings("\n"));

        // Ask for changes names the mockup and version above the message box, and the message sent begins with them.
        await MockupUiTests.ClickAsync(hand, "home.html", ".act.ask");
        _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Remove Mockup home, version 1 from the message", StringComparison.Ordinal)), "the mockup named in the message", Ct);
        // Once the approval's turn has ended, so that the button sends rather than stops.
        _ = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, "composer.send", StringComparison.Ordinal)) && !shown.Any(static element => string.Equals(element.AutomationId, "composer.stop", StringComparison.Ordinal)), "the box ready to send", Ct);
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) && element.Name.StartsWith("About mockup home (version 1):", StringComparison.Ordinal) && element.Name.Contains("Make the header blue", StringComparison.Ordinal)), "the message about the mockup", Ct);
        Assert.Equal(string.Empty, composer.ValueText);
    }

    /// <summary>
    /// Every frame fitted in the pane, then <paramref name="file"/>'s frame selected and its label's Try clicked (from More when the label
    /// folded it), which starts trying it, as a double click on the frame does; where the frame lies then.
    /// </summary>
    private static async Task<(double X, double Y, double Width, double Height)> TryAsync(DesktopApp app, BoardHand hand, string file)
    {
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync("!document.querySelector('.label.selected') && !document.querySelector('.frame.using')", "no frame selected");
        (await app.ElementAsync("preview.board.fit", Ct)).Invoke();
        await hand.RestAsync();
        (double x, double y, double width, double height) = await hand.FrameAsync(file);
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync($"document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === '{file}'", file + " selected");
        await hand.RestAsync();
        if (string.Equals(await hand.EvaluateAsync($"document.querySelector('.label[data-file=\"{file}\"]').classList.contains('folded')"), "true", StringComparison.Ordinal))
        {
            await MockupUiTests.ClickAsync(hand, file, ".act.more");
            await hand.UntilAsync("!document.querySelector('.menu').hidden", "the More menu");
            string at = await hand.EvaluateAsync("(() => { const r = [...document.querySelectorAll('.menu .item')].find((b) => b.textContent === 'Try').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; })()");
            using System.Text.Json.JsonDocument read = System.Text.Json.JsonDocument.Parse(at);
            double[] point = [.. read.RootElement.EnumerateArray().Select(static one => one.GetDouble())];
            await hand.ClickAsync(point[0], point[1]);
        }
        else
        {
            await MockupUiTests.ClickAsync(hand, file, ".act.try");
        }

        await hand.UntilAsync($"document.querySelector('.frame[data-file=\"{file}\"]').classList.contains('using')", file + " in use");
        await hand.RestAsync();
        return await hand.FrameAsync(file);
    }

    /// <summary>Two seconds of the board's own time, in which the noisy mockup's timer calls sendPrompt eight times.</summary>
    private static Task<string> WhileAsync(BoardHand hand) => hand.EvaluateAsync("new Promise((done) => setTimeout(() => done(true), 2000))");
}
