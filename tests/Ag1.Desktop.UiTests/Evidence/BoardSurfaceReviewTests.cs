using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Preview;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The board's surface for the owner's review (2026-12-10): two mockups side by side on it, one selected, at the pane's usual width and wide;
/// closer and farther; its More menu open; empty; in the light and the dark theme. Beside the pictures, what moving the surface costs the
/// page: the time between the frames the browser drew while the board panned and zoomed under the wheel, and the style, layout and script
/// work that took. They are kept in <c>artifacts/mockup-review</c>, which git ignores, with the prefix <c>05-surface-</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardSurfaceReviewTests
{
    /// <summary>How many display frames each run of panning, and of zooming, lasts; each gesture is run this many times.</summary>
    private const int PanFrames = 240;
    private const int ZoomFrames = 120;
    private const int Runs = 3;

    /// <summary>The work of the page that the browser counts, as DevTools names it.</summary>
    private static readonly string[] Work = ["RecalcStyleCount", "RecalcStyleDuration", "LayoutCount", "LayoutDuration", "ScriptDuration", "TaskDuration"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task The_boards_surface_drawn_and_moved_for_the_owners_review(string theme)
    {
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await File.AppendAllTextAsync(DisplayPreferences.FileIn(host.Options.DataDirectory), "theme=" + theme + "\n", Ct);
        TestClient owner = await host.OwnerClientAsync();
        _ = await owner.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody("anthropic", "sk-ant-evidence-0000000000"u8.ToArray()));
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            MockupReviewTests.Call("c1", "mockup", MockupReviewTests.Json(("name", "pricing"), ("html", MockupReviewTests.Pricing), ("title", "Pro plan card"))),
            MockupReviewTests.Call("c2", "mockup", MockupReviewTests.Json(("name", "logo"), ("html", MockupReviewTests.Logo), ("title", "Logo"))),
            ModelScript.Say("A pricing card and a logo.")));
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5", SessionId.Parse(session), "high"));
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);

        await host.PromptAsync(session, "Sketch a pricing card and a logo.");
        foreach (string file in (string[])["pricing.html", "logo.html"])
        {
            await hand.UntilAsync($"(() => {{ const f = document.querySelector('.frame[data-file=\"{file}\"]'); return !!f && !!f.querySelector('iframe.shown'); }})()", file + " loaded", TimeSpan.FromSeconds(60));
        }

        await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.Name, "A pricing card and a logo.", StringComparison.Ordinal)), "the end of the model's turn", Ct);

        // Both side by side, fitted, the pricing card selected: at the pane's usual width, then wide.
        await SelectAsync(app, hand, "pricing.html", fitFirst: true);
        await ShotAsync(hand, $"05-surface-side-by-side-484-{tone}");
        if (string.Equals(tone, "light", StringComparison.Ordinal))
        {
            // The other way for a light theme: dots lighter than the surface rather than darker.
            await hand.EvaluateAsync("document.documentElement.style.setProperty('--dot', 'color-mix(in srgb, var(--card) 75%, var(--surface))')");
            await ShotAsync(hand, $"05-surface-side-by-side-484-{tone}-dots-lighter");
            await hand.EvaluateAsync("document.documentElement.style.removeProperty('--dot')");
        }

        await File.WriteAllTextAsync(Path.Combine(MockupReviewTests.Pictures, $"05-surface-movement-{tone}.txt"), await MovementAsync(hand), Ct);

        // Closer and farther, about the selected card.
        await ZoomAsync(hand, "pricing.html", 2);
        await ShotAsync(hand, $"05-surface-zoom-200-{tone}");
        await ZoomAsync(hand, "pricing.html", 0.5);
        await ShotAsync(hand, $"05-surface-zoom-50-{tone}");

        // The logo, at the pane's right, selected: its label folds Try, Open and Save into More, here open.
        await SelectAsync(app, hand, "logo.html", fitFirst: true);
        await MockupReviewTests.ClickAsync(hand, "logo.html", ".act.more");
        await hand.UntilAsync("!document.querySelector('.menu').hidden", "the More menu open");
        await ShotAsync(hand, $"05-surface-more-menu-{tone}");
        await hand.KeyAsync("Escape", "Escape", 0x1B);

        (await app.ElementAsync("preview.wide", Ct)).Invoke();
        await hand.UntilAsync("innerWidth > 600", "the pane wide");
        await SelectAsync(app, hand, "pricing.html", fitFirst: true);
        await ShotAsync(hand, $"05-surface-side-by-side-wide-{tone}");
        (await app.ElementAsync("preview.wide", Ct)).Invoke();
        await hand.UntilAsync("innerWidth < 600", "the pane at its usual width");

        await EmptyAsync(host, app, hand, $"05-surface-empty-{tone}");
    }

    /// <summary>With <paramref name="fitFirst"/>, every frame fitted first (a click on the empty board, then the header's Fit); then <paramref name="file"/> selected, the board still.</summary>
    private static async Task SelectAsync(DesktopApp app, BoardHand hand, string file, bool fitFirst)
    {
        if (fitFirst)
        {
            await hand.ClickBackgroundAsync();
            await hand.UntilAsync("!document.querySelector('.label.selected')", "no frame selected");
            (await app.ElementAsync("preview.board.fit", Ct)).Invoke();
            await hand.RestAsync();
        }

        (double x, double y, double width, double height) = await hand.FrameAsync(file);
        await hand.ClickAsync(x + (width / 2), y + (height / 2));
        await hand.UntilAsync($"document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === '{file}'", file + " selected");
        await hand.RestAsync();
        await MockupReviewTests.Settled(hand);
    }

    /// <summary>The board zoomed to <paramref name="zoom"/> about the middle of <paramref name="file"/>'s frame, by Ctrl and the wheel, and still.</summary>
    private static async Task ZoomAsync(BoardHand hand, string file, double zoom)
    {
        for (int turn = 0; turn < 3; turn++)
        {
            double now = double.Parse(await hand.EvaluateAsync("new DOMMatrixReadOnly(document.getElementById('layer').style.transform).a"), CultureInfo.InvariantCulture);
            if (Math.Abs((now / zoom) - 1) < 0.02)
            {
                break;
            }

            (double x, double y, double width, double height) = await hand.FrameAsync(file);
            await hand.WheelAsync(Math.Clamp(x + (width / 2), 8, 470), Math.Clamp(y + (height / 2), 40, 680), 0, -Math.Log(zoom / now) / 0.002, ctrl: true);
            await hand.RestAsync();
        }

        await MockupReviewTests.Settled(hand);
    }

    /// <summary>
    /// The board panned by the wheel for <see cref="PanFrames"/> display frames, and zoomed by Ctrl and the wheel for <see cref="ZoomFrames"/>,
    /// one turn of the wheel each frame, <see cref="Runs"/> times each: for each run the time between drawn frames (middle, 95th part, most,
    /// and how many took over 20 ms) and the page's work the browser counted meanwhile.
    /// </summary>
    private static async Task<string> MovementAsync(BoardHand hand)
    {
        _ = await hand.CallAsync("Performance.enable", "{}");
        var lines = new StringBuilder();
        lines.Append(await hand.EvaluateAsync("innerWidth + 'x' + innerHeight + ' page at ' + devicePixelRatio + 'x'")).Append('\n');
        foreach ((string kind, int frames, string turn) in ((string, int, string)[])[
            ("pan", PanFrames, "{ deltaX: 8 * way(i, 60), deltaY: 4 * way(i, 60) }"),
            ("zoom", ZoomFrames, "{ ctrlKey: true, deltaY: 12 * way(i, 30) }")])
        {
            for (int run = 1; run <= Runs; run++)
            {
                Dictionary<string, double> before = await MetricsAsync(hand);
                string gaps = await hand.EvaluateAsync($$"""
                    (async () => {
                      const board = document.getElementById('board');
                      const r = board.getBoundingClientRect();
                      const way = (i, every) => (Math.floor(i / every) % 2 ? -1 : 1);
                      const frame = () => new Promise((done) => requestAnimationFrame(done));
                      const gaps = [];
                      let last = await frame();
                      for (let i = 0; i < {{frames}}; i++) {
                        board.dispatchEvent(new WheelEvent('wheel', Object.assign({ clientX: r.left + r.width / 2, clientY: r.top + r.height / 2, bubbles: true, cancelable: true }, {{turn}})));
                        const now = await frame();
                        gaps.push(now - last);
                        last = now;
                      }
                      gaps.sort((a, b) => a - b);
                      const part = (q) => (Math.round(gaps[Math.min(gaps.length - 1, Math.floor(q * gaps.length))] * 10) / 10);
                      return 'frames ' + gaps.length + ', between frames middle ' + part(0.5) + ' ms, 95th ' + part(0.95) + ' ms, most ' + part(1) + ' ms, over 20 ms ' + gaps.filter((g) => g > 20).length;
                    })()
                    """);
                Dictionary<string, double> after = await MetricsAsync(hand);
                using JsonDocument said = JsonDocument.Parse(gaps);
                lines.Append(kind).Append(' ').Append(run).Append(": ").Append(said.RootElement.GetString());
                foreach (string name in Work)
                {
                    double spent = after.GetValueOrDefault(name) - before.GetValueOrDefault(name);
                    lines.Append(", ").Append(name).Append(' ').Append(name.EndsWith("Duration", StringComparison.Ordinal)
                        ? (spent * 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                        : spent.ToString("0", CultureInfo.InvariantCulture));
                }

                lines.Append('\n');
                await hand.RestAsync();
            }
        }

        return lines.ToString();
    }

    /// <summary>The page's metrics as DevTools counts them, by name.</summary>
    private static async Task<Dictionary<string, double>> MetricsAsync(BoardHand hand)
    {
        using JsonDocument metrics = JsonDocument.Parse(await hand.CallAsync("Performance.getMetrics", "{}"));
        return metrics.RootElement.GetProperty("metrics").EnumerateArray().ToDictionary(static one => one.GetProperty("name").GetString()!, static one => one.GetProperty("value").GetDouble(), StringComparer.Ordinal);
    }

    /// <summary>The empty board a person can meet: a second chat's model opens its empty <c>mockups/</c> folder with the preview tool.</summary>
    private static async Task EmptyAsync(DesktopHost host, DesktopApp app, BoardHand hand, string name)
    {
        string other = await host.CreateSessionAsync(DesktopHost.Script(
            MockupReviewTests.Call("e1", "preview", MockupReviewTests.Json(("action", "open"), ("target", "mockups/"))),
            ModelScript.Say("The mockups folder is empty.")));
        Directory.CreateDirectory(Path.Combine(host.WorkspaceOf(other), "mockups"));
        (await app.ElementAsync("sidebar.session." + other, Ct)).Select();
        await host.PromptAsync(other, "Open the mockups folder.");
        await hand.UntilAsync("!document.getElementById('empty').hidden && document.getElementById('empty').textContent.startsWith('No mockups yet')", "the empty board", TimeSpan.FromSeconds(60));
        await MockupReviewTests.Settled(hand);
        await ShotAsync(hand, name);
    }

    private static Task ShotAsync(BoardHand hand, string name) => MockupReviewTests.PaneAsync(hand, name);
}
