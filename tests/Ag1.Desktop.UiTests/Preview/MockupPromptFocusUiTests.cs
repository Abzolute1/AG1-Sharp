using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The board's own gestures lend a mockup nothing (2026-12-10, before the first install), with every gesture real pointer input. Trying a
/// mockup by a double click on the board gives the board's page the browser's transient activation; a mockup whose own click is still
/// live may then take the keyboard by its own script, which raises blur on the board even while the message box has the keyboard, and
/// call sendPrompt: nothing more reaches the box than the one prompt of the owner's click. A mockup whose activation has lapsed cannot
/// take the keyboard at all. The activation lapses 5 s after the last gesture in WebView2, measured here; the board takes no prompt
/// within 6 s of the owner's last gesture on the board itself, so a click on a mockup's button just after trying it puts nothing there.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MockupPromptFocusUiTests
{
    // A mockup with two buttons that ask for a change; once its lower one is clicked, it takes the keyboard and calls sendPrompt every
    // tenth of a second.
    private const string Grab = "<input id=\"i\" style=\"display:block;height:20px\">"
        + "<button id=\"a\" style=\"display:block;width:100%;height:120px\" onclick=\"sendPrompt('Words from the upper button')\">Upper</button>"
        + "<button id=\"b\" style=\"display:block;width:100%;height:120px\">Lower</button><script>"
        + "let clicked = false; document.getElementById('b').addEventListener('click', () => { clicked = true; sendPrompt('Words from the click'); });"
        + "setInterval(() => { if (!clicked) return; try { document.getElementById('i').focus(); window.focus(); } catch (e) { } sendPrompt('Words after a grab'); }, 100);"
        + "</script>";

    // The board's page's record of its blur events and the owner's presses, and of the browser's activation every 20 ms.
    private const string Log = "(() => { window.__log = []; const at = () => Math.round(performance.now()); "
        + "const what = () => (document.activeElement ? document.activeElement.tagName : '') + ' active=' + navigator.userActivation.isActive; "
        + "window.addEventListener('blur', () => __log.push(at() + ' blur ' + what())); "
        + "window.addEventListener('pointerdown', (e) => { if (e.isTrusted) __log.push(at() + ' pointerdown ' + what()); }, true); "
        + "window.__seen = []; setInterval(() => __seen.push([at(), navigator.userActivation.isActive]), 20); return true; })()";

    private const string Owners = "My own words";
    private const string Clicked = Owners + "\nWords from the click";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_real_double_click_on_the_board_lends_a_mockup_that_takes_the_keyboard_nothing()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            MockupUiTests.Call("c1", "mockup", MockupUiTests.Json(("name", "grab"), ("html", Grab), ("title", "Grab"))),
            ModelScript.Say("Here it is.")));
        _ = await MockupUiTests.WithModelAsync(host, session);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);
        Element composer = await app.ElementAsync("composer.input", Ct);
        await host.PromptAsync(session, "Sketch it.");
        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "Here it is.", StringComparison.Ordinal)), "the end of the model's turn", Ct);
        await hand.UntilAsync("!!document.querySelector('.frame[data-file=\"grab.html\"] iframe.shown')", "the mockup");
        _ = await hand.EvaluateAsync(Log);
        composer.SetValue(Owners);

        // 1. Just after the owner's double click, a real click on the mockup's button puts nothing in the box: the board's gesture is too near.
        await TryAsync(hand);
        await ClickButtonAsync(hand, 0.3);
        await WhileAsync(hand, 1500);
        Assert.Equal(Owners, composer.ValueText);
        await StopAsync(hand);
        await WhileAsync(hand, 7000);

        // 2. Well after it, the owner's click puts the button's words in the box, which takes the keyboard.
        await TryAsync(hand);
        await WhileAsync(hand, 6500);
        await ClickButtonAsync(hand, 0.78);
        await app.Uia.UntilAsync(() => composer.ValueText.Contains("click", StringComparison.Ordinal) ? composer : null, TimeSpan.FromSeconds(30), "the button's words in the message box", Ct);
        Assert.True(composer.HasKeyboardFocus, "The owner's click should leave the keyboard in the message box.");

        // 3. The owner stops trying it and tries it again by a double click while the mockup's own click is live: the mockup takes the
        //    keyboard, which the board sees as blur even though the message box has the keyboard, and calls sendPrompt; nothing more comes.
        await StopAsync(hand);
        double tried = await TryAsync(hand);
        await WhileAsync(hand, 4000);
        string log = await hand.EvaluateAsync("__log.join(' | ')");
        Assert.True(await BlurAfterAsync(hand, tried), "The mockup should take the keyboard from the board. " + log);
        Assert.True(composer.HasKeyboardFocus, "The message box should keep the keyboard. " + log);
        Assert.Equal(Clicked, composer.ValueText.ReplaceLineEndings("\n"));

        // 4. Once the mockup's own activation has lapsed it cannot take the keyboard at all; a double click lends it none.
        await StopAsync(hand);
        await WhileAsync(hand, 7000);
        tried = await TryAsync(hand);
        await WhileAsync(hand, 4000);
        Assert.False(await BlurAfterAsync(hand, tried), "A mockup with no activation of its own took the keyboard. " + await hand.EvaluateAsync("__log.join(' | ')"));
        Assert.Equal(Clicked, composer.ValueText.ReplaceLineEndings("\n"));

        // How long one gesture keeps the page's activation in WebView2: from that double click's last press to the first moment it lapsed.
        await WhileAsync(hand, 3000);
        string at = tried.ToString(CultureInfo.InvariantCulture);
        double press = Number(await hand.EvaluateAsync($"Math.max(...__log.filter((one) => one.includes(' pointerdown ') && parseFloat(one) > {at}).map((one) => parseFloat(one)))"));
        string after = press.ToString(CultureInfo.InvariantCulture);
        double lapsed = Number(await hand.EvaluateAsync($"(__seen.find((one) => one[0] > {after} && !one[1]) || [NaN])[0]"));
        TestContext.Current.TestOutputHelper?.WriteLine($"The board's activation lapsed {lapsed - press:0} ms after the owner's last press.");
        Assert.InRange(lapsed - press, 4500, 5500);
        Assert.Equal(Clicked, composer.ValueText.ReplaceLineEndings("\n"));
    }

    /// <summary>A real double click on the mockup, which starts trying it; the board's time just before it.</summary>
    private static async Task<double> TryAsync(BoardHand hand)
    {
        (double x, double y, double width, double height) = await hand.FrameAsync("grab.html");
        double before = Number(await hand.EvaluateAsync("performance.now()"));
        await hand.ClickAsync(x + (width / 2), y + (height / 2), 2);
        await hand.UntilAsync("document.querySelector('.frame[data-file=\"grab.html\"]').classList.contains('using')", "the mockup in use");
        return before;
    }

    /// <summary>A real click at <paramref name="down"/> of the mockup's height: its upper button at 0.3, its lower one at 0.78.</summary>
    private static async Task ClickButtonAsync(BoardHand hand, double down)
    {
        (double x, double y, double width, double height) = await hand.FrameAsync("grab.html");
        await hand.ClickAsync(x + (width / 2), y + (height * down));
    }

    private static async Task StopAsync(BoardHand hand)
    {
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync("!document.querySelector('.frame.using')", "no mockup in use");
    }

    private static async Task<bool> BlurAfterAsync(BoardHand hand, double tried) => string.Equals(
        await hand.EvaluateAsync($"__log.some((one) => parseFloat(one) > {tried.ToString(CultureInfo.InvariantCulture)} && one.includes(' blur IFRAME'))"), "true", StringComparison.Ordinal);

    private static double Number(string json) => double.Parse(json, CultureInfo.InvariantCulture);

    private static Task<string> WhileAsync(BoardHand hand, int ms) => hand.EvaluateAsync("new Promise((done) => setTimeout(() => done(true), " + ms.ToString(CultureInfo.InvariantCulture) + "))");
}
