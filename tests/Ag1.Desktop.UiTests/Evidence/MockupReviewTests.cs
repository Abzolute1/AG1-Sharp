using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Preview;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the mockup board for the owner's review (2026-12-10): realistic mockups shown by a scripted model in an unseen window against
/// a real Host, in the light and the dark theme. Each picture of the pane is the board's page as the browser drew it, labels included, at
/// the pane's own size; the window's pictures show the pane beside the conversation, with a mockup's card. They are kept in
/// <c>artifacts/mockup-review</c>, which git ignores. Nothing types into or shows a window: the owner's gestures on the board are the
/// browser's own input events.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MockupReviewTests
{
    /// <summary>A settings form that leans only on the base stylesheet and its variables.</summary>
    private const string Settings = """
        <h2>Workspace settings</h2>
        <p class="muted">Choose how this workspace is named, who owns it and who hears about changes.</p>
        <div class="stack" style="max-width: 420px">
          <div><label for="name">Workspace name</label><input id="name" value="Northwind design" style="width: 100%"></div>
          <div><label for="mail">Owner's email</label><input id="mail" type="email" value="owner@example.com" style="width: 100%"></div>
          <div><label for="theme">Theme</label><select id="theme"><option>Follow the app</option><option>Light</option><option>Dark</option></select></div>
          <div class="row"><input id="weekly" type="checkbox" checked><label for="weekly" style="margin: 0">Email me a weekly summary</label></div>
          <div class="row"><button class="primary">Save changes</button><button>Cancel</button></div>
        </div>
        <hr>
        <h3>Members</h3>
        <table>
          <thead><tr><th>Name</th><th>Role</th><th>Last active</th></tr></thead>
          <tbody>
            <tr><td>Ada Byron</td><td>Owner</td><td>Today</td></tr>
            <tr><td>Grace Hopper</td><td>Editor</td><td>Yesterday</td></tr>
            <tr><td>Alan Turing</td><td>Viewer</td><td>3 days ago</td></tr>
          </tbody>
        </table>
        """;

    /// <summary>Version 2: a plan card at the top and a danger zone at the end.</summary>
    private static readonly string SettingsRevised = Settings
        .Replace("<h2>Workspace settings</h2>", "<div class=\"card row\" style=\"justify-content: space-between; margin-bottom: 16px\"><div><strong>Team plan</strong><br><small>5 of 10 seats used</small></div><button class=\"primary\">Add seats</button></div>\n<h2>Workspace settings</h2>", StringComparison.Ordinal)
        + "\n<hr>\n<h3 style=\"color: var(--danger)\">Danger zone</h3>\n<p class=\"muted\">Deleting the workspace removes its files for everyone.</p>\n<button style=\"border-color: var(--danger); color: var(--danger)\">Delete workspace</button>";

    internal const string Pricing = """
        <div class="card stack" style="max-width: 300px">
          <div class="row" style="justify-content: space-between"><h3 style="margin: 0">Pro</h3><small>Most chosen</small></div>
          <div><span style="font-size: 32px; font-weight: 600">$12</span> <span class="muted">per seat a month</span></div>
          <ul style="margin: 0"><li>Unlimited projects</li><li>Version history</li><li>Priority support</li></ul>
          <button class="primary">Start a free trial</button>
          <small>No card needed for 14 days.</small>
        </div>
        """;

    internal const string Logo = """
        <svg xmlns="http://www.w3.org/2000/svg" width="320" height="200" viewBox="0 0 320 200">
          <rect width="320" height="200" rx="24" fill="#10213f"/>
          <circle cx="92" cy="100" r="44" fill="#5b8def"/>
          <path d="M70 120 L92 72 L114 120 Z" fill="#ffffff"/>
          <text x="152" y="96" font-family="Segoe UI, sans-serif" font-size="30" font-weight="600" fill="#ffffff">Northwind</text>
          <text x="152" y="126" font-family="Segoe UI, sans-serif" font-size="15" fill="#9fb3d9">design studio</text>
        </svg>
        """;

    private const string Landing = """
        <!DOCTYPE html>
        <html>
        <head>
        <meta name="ag1s-frame" content="width=1024,height=640">
        <title>Northwind landing</title>
        <style>
          body { margin: 0; font: 16px/1.5 Georgia, serif; color: #2b2118; background: #f6efe4; }
          header { display: flex; justify-content: space-between; align-items: center; padding: 20px 48px; }
          header b { font-size: 20px; letter-spacing: 0.04em; }
          nav a { margin-left: 24px; color: #2b2118; text-decoration: none; }
          .hero { padding: 72px 48px; display: grid; grid-template-columns: 1.2fr 1fr; gap: 48px; align-items: center; }
          h1 { font-size: 52px; line-height: 1.05; margin: 0 0 20px; }
          .cta { display: inline-block; padding: 14px 26px; border-radius: 999px; background: #c2410c; color: #fff; text-decoration: none; }
          .art { height: 300px; border-radius: 24px; background: linear-gradient(135deg, #fdba74, #c2410c 60%, #7c2d12); }
        </style>
        </head>
        <body>
        <header><b>NORTHWIND</b><nav><a href="#">Work</a><a href="#">Studio</a><a href="#">Contact</a></nav></header>
        <section class="hero">
          <div><h1>Spaces that work as hard as you do.</h1><p>We design offices, studios and shops that people are glad to come back to.</p><a class="cta" href="#">See our work</a></div>
          <div class="art"></div>
        </section>
        </body>
        </html>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "mockup-review");

    [Theory]
    [InlineData(nameof(ThemeChoice.Light))]
    [InlineData(nameof(ThemeChoice.Graphite))]
    public async Task The_board_of_mockups_drawn_for_the_owners_review(string theme)
    {
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string preferences = DisplayPreferences.FileIn(host.Options.DataDirectory);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await File.AppendAllTextAsync(preferences, "theme=" + theme + "\n", Ct);

        // A provider's key before the app starts, as an owner has, so the conversation is drawn rather than the first run's choice of a
        // model; the chat itself is made once the desktop shows previews, so it is offered the mockup tool.
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Call("c1", "mockup", Json(("name", "settings"), ("html", Settings), ("title", "Workspace settings"))),
            ModelScript.Say("Here are the workspace settings."),
            Call("c2", "mockup", Json(("name", "settings"), ("html", SettingsRevised), ("title", "Workspace settings, with plan"))),
            ModelScript.Say("Version 2 adds the plan and a danger zone."),
            Call("c3", "mockup", Json(("name", "pricing"), ("html", Pricing), ("title", "Pro plan card"))),
            Call("c4", "mockup", Json(("name", "logo"), ("html", Logo), ("title", "Logo"))),
            ModelScript.Say("A pricing card and a logo."),
            Call("c5", "mockup", Json(("name", "landing"), ("html", Landing))),
            ModelScript.Say("And a landing page with its own styling.")));

        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", SessionId.Parse(session), "high"));
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);

        // 1. A bare fragment on the base stylesheet, drawn as tall as its content.
        await host.PromptAsync(session, "Sketch the workspace settings.");
        await LoadedAsync(app, hand, "settings.html", "Here are the workspace settings.");
        await PaneAsync(hand, $"01-fragment-settings-{tone}");
        Window(app, $"01-fragment-settings-{tone}-window");
        // How large the shown mockup is drawn, beside the picture: the page's size, the frame's width and the zoom.
        string drawn = await hand.EvaluateAsync(
            "innerWidth + 'x' + innerHeight + ' page, frame ' + document.querySelector('.frame[data-file=\"settings.html\"]').style.width + ', drawn ' + Math.round(document.querySelector('.frame[data-file=\"settings.html\"]').getBoundingClientRect().width) + 'px wide'");
        await File.WriteAllTextAsync(Path.Combine(Pictures, $"01-fragment-settings-{tone}.txt"), drawn, Ct);

        // 2. Version 2, selected so its label shows the stepper; then stepped back to version 1.
        await host.PromptAsync(session, "Add the plan and a danger zone.");
        await LoadedAsync(app, hand, "settings.html", "Version 2 adds the plan and a danger zone.");
        await hand.UntilAsync("document.querySelector('.label[data-file=\"settings.html\"] .version').textContent === 'v2 of 2'", "version 2 shown");
        await ClickAsync(hand, "settings.html", ".name");
        await hand.RestAsync();
        await PaneAsync(hand, $"02-version-2-stepper-{tone}");
        await ClickAsync(hand, "settings.html", ".act.back");
        await hand.UntilAsync("document.querySelector('.label[data-file=\"settings.html\"] .version').textContent === 'v1 of 2' && !!document.querySelector('.frame[data-file=\"settings.html\"] iframe.shown')", "version 1 shown");
        await Settled(hand);
        await PaneAsync(hand, $"03-stepped-back-to-version-1-{tone}");
        await ClickAsync(hand, "settings.html", ".act.forward");
        await hand.UntilAsync("document.querySelector('.label[data-file=\"settings.html\"] .version').textContent === 'v2 of 2'", "version 2 again");

        // 3. Two more names side by side, a fragment and an SVG; the pricing card selected, so Approve, Ask for changes and Save show.
        await host.PromptAsync(session, "Add a pricing card and a logo.");
        await LoadedAsync(app, hand, "logo.html", "A pricing card and a logo.");
        await SideBySideAsync(app, hand, tone);
        await MoreMenuAsync(hand, tone);

        // 4. A whole document with its own styling, and the window with the pane beside the conversation and the mockups' cards.
        await host.PromptAsync(session, "And a landing page.");
        await LoadedAsync(app, hand, "landing.html", "And a landing page with its own styling.");
        await PaneAsync(hand, $"05-full-document-{tone}");
        await app.UntilAsync(static shown => shown.Any(static element => element.Name.StartsWith("Mockup ", StringComparison.Ordinal) && element.Name.Contains(": landing · version 1", StringComparison.Ordinal)), "the landing page's card", Ct);
        Window(app, $"06-transcript-card-{tone}-window");

        // 6. The board of a chat with no mockups yet, as the pane draws it.
        await EmptyAsync(host, app, hand, tone);
    }

    /// <summary>
    /// Three mockups side by side at the pane's usual width: the middle one, then the rightmost, selected, each label starting at its own
    /// frame. The rightmost's label has folded Try, Open and Save into More.
    /// </summary>
    private static async Task SideBySideAsync(DesktopApp app, BoardHand hand, string tone)
    {
        // The header's Fit fits the selected frame, and all of them once a click on the empty board has selected none.
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync("!document.querySelector('.label.selected')", "no frame selected");
        (await app.ElementAsync("preview.board.fit", Ct)).Invoke();
        await hand.RestAsync();
        (double x, double y, double width, double height) = await hand.FrameAsync("pricing.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync("document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === 'pricing.html'", "the pricing card selected");
        await hand.RestAsync();
        await Settled(hand);
        await PaneAsync(hand, $"04-side-by-side-selected-middle-{tone}");
        await AnchoredAsync(hand, "pricing.html", tone);

        // The rightmost frame selected: its label still starts at its own frame, the board panning to make room if it must.
        (x, y, width, height) = await hand.FrameAsync("logo.html");
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync("document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === 'logo.html'", "the logo selected");
        await hand.RestAsync();
        await Settled(hand);
        await PaneAsync(hand, $"04-side-by-side-selected-rightmost-{tone}");
        Assert.True(await AnchoredAsync(hand, "logo.html", tone), "The logo's label at the pane's right should have folded Try, Open and Save into More.");
    }

    /// <summary>Try, Open and Save, folded into More, open in a small menu that Escape and a click elsewhere close, focus back on More.</summary>
    private static async Task MoreMenuAsync(BoardHand hand, string tone)
    {
        const string Menu = "document.querySelector('.menu')";
        const string More = "document.querySelector('.label[data-file=\"logo.html\"] .act.more')";
        await ClickAsync(hand, "logo.html", ".act.more");
        await hand.UntilAsync($"!{Menu}.hidden", "the More menu open");
        Assert.Equal("[\"Try\",\"Open\",\"Save\"]", await hand.EvaluateAsync($"[...{Menu}.children].map((b) => b.textContent)"));
        Assert.Equal("true", await hand.EvaluateAsync($"document.activeElement === {Menu}.firstElementChild && {More}.getAttribute('aria-expanded') === 'true'"));
        await hand.KeyAsync("ArrowDown", "ArrowDown", 0x28);
        Assert.Equal("\"Open\"", await hand.EvaluateAsync("document.activeElement.textContent"));
        await PaneAsync(hand, $"04-more-menu-open-{tone}");
        await hand.KeyAsync("Escape", "Escape", 0x1B);
        await hand.UntilAsync($"{Menu}.hidden && document.activeElement === {More} && {More}.getAttribute('aria-expanded') === 'false'", "the menu closed by Escape, focus on More");
        await ClickAsync(hand, "logo.html", ".act.more");
        await hand.UntilAsync($"!{Menu}.hidden", "the More menu open again");
        await hand.ClickBackgroundAsync();
        await hand.UntilAsync($"{Menu}.hidden", "the menu closed by a click elsewhere");
    }

    /// <summary>Waits for <paramref name="file"/>'s frame loaded and the model's turn ended with <paramref name="said"/>.</summary>
    private static async Task LoadedAsync(DesktopApp app, BoardHand hand, string file, string said)
    {
        await hand.UntilAsync($"(() => {{ const f = document.querySelector('.frame[data-file=\"{file}\"]'); return !!f && !!f.querySelector('iframe.shown'); }})()", file + " loaded", TimeSpan.FromSeconds(60));
        await app.UntilAsync(shown => shown.Any(element => string.Equals(element.Name, said, StringComparison.Ordinal)), "the end of the model's turn", Ct);
        await hand.RestAsync();
        await Settled(hand);
    }

    /// <summary>Lets a measured frame take its height and the board refit before a picture.</summary>
    internal static Task<string> Settled(BoardHand hand) => hand.EvaluateAsync("new Promise((done) => setTimeout(() => done(true), 900))");

    /// <summary>The board's page as the browser drew it: the whole pane's content, labels included, at the pane's size.</summary>
    internal static Task PaneAsync(BoardHand hand, string name) => hand.ShotAsync(Path.Combine(Pictures, name + ".png"));

    /// <summary>The whole window, as it draws itself, once still.</summary>
    private static void Window(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }

    /// <summary>
    /// An empty board: the Host opens no board of mockups for a chat that has none, so the empty board a person can meet is a folder's, a
    /// second chat's model opening its empty <c>mockups/</c> folder with the preview tool.
    /// </summary>
    private static async Task EmptyAsync(DesktopHost host, DesktopApp app, BoardHand hand, string tone)
    {
        string other = await host.CreateSessionAsync(DesktopHost.Script(
            Call("e1", "preview", Json(("action", "open"), ("target", "mockups/"))),
            ModelScript.Say("The mockups folder is empty.")));
        Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(other), "mockups"));
        (await app.ElementAsync("sidebar.session." + other, Ct)).Select();
        await host.PromptAsync(other, "Open the mockups folder.");
        await hand.UntilAsync("!document.getElementById('empty').hidden && document.getElementById('empty').textContent.startsWith('No mockups yet')", "the empty board", TimeSpan.FromSeconds(60));
        await Settled(hand);
        await PaneAsync(hand, $"07-empty-board-{tone}");
    }

    /// <summary>
    /// The selected label of <paramref name="file"/> starts at its frame's left edge and ends inside the pane; what it sheds goes in order,
    /// the title before Try, Open and Save; the name, Approve and Ask for changes are always drawn. Its measures go beside the pictures.
    /// Whether it folded into More.
    /// </summary>
    private static async Task<bool> AnchoredAsync(BoardHand hand, string file, string tone)
    {
        string facts = await hand.EvaluateAsync($$"""
            (() => {
              const label = document.querySelector('.label[data-file="{{file}}"]');
              const frame = document.querySelector('.frame[data-file="{{file}}"]').getBoundingClientRect();
              const r = label.getBoundingClientRect();
              const drawn = (part) => { const one = label.querySelector(part); return !!one && one.getBoundingClientRect().width > 0; };
              return { label: Math.round(r.left), frame: Math.round(frame.left), right: Math.round(r.right), page: innerWidth,
                shed: label.classList.contains('shed'), folded: label.classList.contains('folded'),
                kept: drawn('.name') && drawn('.approve') && drawn('.ask') };
            })()
            """);
        await File.WriteAllTextAsync(Path.Combine(Pictures, $"04-{file[..^5]}-{tone}.txt"), facts, Ct);
        using JsonDocument read = JsonDocument.Parse(facts);
        JsonElement root = read.RootElement;
        Assert.InRange(root.GetProperty("label").GetInt32() - root.GetProperty("frame").GetInt32(), -1, 1);
        Assert.True(root.GetProperty("right").GetInt32() <= root.GetProperty("page").GetInt32(), file + "'s label runs past the pane: " + facts);
        Assert.True(root.GetProperty("kept").GetBoolean(), file + "'s label lost its name, Approve or Ask for changes: " + facts);
        bool folded = root.GetProperty("folded").GetBoolean();
        Assert.True(!folded || root.GetProperty("shed").GetBoolean(), file + "'s label folded its actions before shedding its title: " + facts);
        return folded;
    }

    internal static async Task ClickAsync(BoardHand hand, string file, string part)
    {
        string box = await hand.EvaluateAsync($"(() => {{ const r = document.querySelector('.label[data-file=\"{file}\"] {part}').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2, r.width]; }})()");
        using JsonDocument at = JsonDocument.Parse(box);
        double[] point = [.. at.RootElement.EnumerateArray().Select(static one => one.GetDouble())];
        Assert.True(point[2] > 0, "The " + part + " part is not drawn on " + file + "'s label.");
        await hand.ClickAsync(point[0], point[1]);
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
