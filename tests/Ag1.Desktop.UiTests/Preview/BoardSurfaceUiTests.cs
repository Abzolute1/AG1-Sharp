using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Desktop.UiTests.Evidence;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The board's dotted surface (2026-12-10): its dots lie on one grid of the surface that moves and zooms with the frames, 24 screen pixels
/// apart at 100%, stepping by twos to stay within a window of exactly two centred on 24 (24/√2 up to, not including, 24·√2), so that 50%,
/// 100% and 200% all draw 24; with the system's forced colours the surface is plain.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class BoardSurfaceUiTests
{
    /// <summary>The pitch at 100%, and the window's edges as the board computes them: the upper edge is the lower one doubled.</summary>
    private const double Dot = 24;
    private static readonly double Least = Dot / Math.Sqrt(2);
    private static readonly double Most = Least * 2;

    /// <summary>What the page draws now: the zoom, the view's offset, the dots' pitch and where their layer lies, and the page's pixel ratio.</summary>
    private const string Drawn = """
        (() => {
          const layer = document.getElementById('layer').attributeStyleMap.get('transform');
          const dots = document.getElementById('dots');
          const moved = dots.attributeStyleMap.get('transform')[0];
          return [layer[1].x.value, layer[0].x.value, layer[0].y.value, parseFloat(dots.style.backgroundSize), parseFloat(dots.style.backgroundPosition), moved.x.value, moved.y.value, devicePixelRatio];
        })()
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_dots_keep_to_the_surfaces_grid_stepping_by_twos_within_a_window_of_two_round_24_pixels_and_forced_colours_draw_none()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        await using DesktopApp app = await BoardApp.LaunchAsync(host, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            MockupReviewTests.Call("c1", "mockup", MockupReviewTests.Json(("name", "pricing"), ("html", MockupReviewTests.Pricing))),
            ModelScript.Say("A pricing card.")));
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        var hand = new BoardHand(host.Options.DataDirectory);
        await host.PromptAsync(session, "Sketch a pricing card.");
        await hand.UntilAsync("!!document.querySelector('.frame[data-file=\"pricing.html\"] iframe.shown')", "the pricing card", TimeSpan.FromSeconds(60));
        await hand.RestAsync();

        await ExactlyAsync(hand);

        // Out to the least zoom and in to the most, a turn of the wheel at a time, panning between turns: every pitch is checked on the way,
        // and the way crosses the grid's steps more than once.
        var pitches = new HashSet<double>();
        for (int turn = 0; turn < 140; turn++)
        {
            double deltaY = turn < 60 ? 45 : -45;
            await hand.WheelAsync(240, 300, 0, deltaY, ctrl: true);
            await hand.WheelAsync(240, 300, 7, 3);
            await hand.EvaluateAsync("new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(() => done(1))))");
            pitches.Add(OnTheGrid(await hand.EvaluateAsync(Drawn)));
        }

        Assert.Contains(pitches, static p => p < Dot - 1);
        Assert.Contains(pitches, static p => p > Dot + 1);

        // The pitch drawn on the board at the zooms the owner's review names, kept beside the pictures.
        var measured = new StringBuilder();
        foreach (double zoom in (double[])[0.37, 0.5, 0.7, 1, 1.41, 2])
        {
            double drawn = await ZoomedAsync(hand, zoom);
            measured.Append(string.Create(CultureInfo.InvariantCulture, $"{zoom * 100:0}%: dots {drawn:0.##} px apart on the screen\n"));
        }

        Directory.CreateDirectory(MockupReviewTests.Pictures);
        await File.WriteAllTextAsync(Path.Combine(MockupReviewTests.Pictures, "05-surface-pitches.txt"), measured.ToString(), Ct);

        // With forced colours the surface is the system's Canvas and there are no dots.
        _ = await hand.CallAsync("Emulation.setEmulatedMedia", """{"features":[{"name":"forced-colors","value":"active"}]}""");
        Assert.Equal("[\"none\",true]", await hand.EvaluateAsync(
            "[getComputedStyle(document.getElementById('dots')).display, getComputedStyle(document.body).backgroundColor === (() => { const probe = document.createElement('i'); probe.style.color = 'Canvas'; document.body.append(probe); const c = getComputedStyle(probe).color; probe.remove(); return c; })()]"));
        _ = await hand.CallAsync("Emulation.setEmulatedMedia", """{"features":[]}""");
        Assert.Equal("\"block\"", await hand.EvaluateAsync("getComputedStyle(document.getElementById('dots')).display"));
    }

    /// <summary>
    /// The board's own step, its constants and function as board.js ships them, run in the board's page at zooms a gesture cannot land on
    /// exactly: 25%, 50%, 100%, 200% and 400% draw 24 px; the window's lower edge is in it and its upper edge is not, so a zoom on an edge
    /// has one pitch; the zooms just either side of an edge go to its two sides.
    /// </summary>
    private static async Task ExactlyAsync(BoardHand hand)
    {
        string script = (await File.ReadAllTextAsync(Path.Combine(RepositoryPaths.Root, "src", "Ag1.Host", "Preview", "Board", "Page", "board.js"), Ct)).ReplaceLineEndings("\n");
        string constants = string.Join("\n", Regex.Matches(script, @"^  const DOT(?:_LEAST|_MOST)? = [^\n]+;$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).Select(static one => one.Value));
        string step = Regex.Match(script, @"^  function pitch\(z\) \{\n.*?^  \}$", RegexOptions.Multiline | RegexOptions.Singleline, TimeSpan.FromSeconds(1)).Value;
        Assert.False(string.IsNullOrEmpty(step), "board.js has no function pitch(z).");
        string answer = await hand.EvaluateAsync($$"""
            (() => {
            {{constants}}
            {{step}}
              const edge = DOT_MOST / DOT;
              return [DOT_LEAST, DOT_MOST, DOT * edge === DOT_MOST,
                pitch(0.25), pitch(0.5), pitch(1), pitch(2), pitch(4),
                pitch(DOT_LEAST / DOT), pitch(edge), pitch(edge * (1 - 1e-9)), pitch(edge * (1 + 1e-9)), pitch(DOT_LEAST / DOT * (1 - 1e-9))];
            })()
            """);
        using JsonDocument read = JsonDocument.Parse(answer);
        JsonElement[] got = [.. read.RootElement.EnumerateArray()];
        Assert.Equal(Least, got[0].GetDouble());
        Assert.Equal(Most, got[1].GetDouble());
        for (int at = 3; at <= 7; at++)
        {
            Assert.Equal(Dot, got[at].GetDouble());
        }

        Assert.Equal(Least, got[8].GetDouble());
        // On the upper edge: halved to the lower, never left at the upper (when the zoom times 24 is the edge exactly, as it is here).
        Assert.True(got[2].GetBoolean(), "The test's edge zoom should land on the upper edge exactly.");
        Assert.Equal(Least, got[9].GetDouble());
        Assert.InRange(got[10].GetDouble(), Most - 1e-6, Most);
        Assert.True(got[10].GetDouble() < Most, "Just under the upper edge the pitch stays under it.");
        Assert.InRange(got[11].GetDouble(), Least, Least + 1e-6);
        Assert.InRange(got[12].GetDouble(), Most - 1e-6, Most);
    }

    /// <summary>The board zoomed to about <paramref name="zoom"/> by Ctrl and the wheel, still; its drawn pitch, checked.</summary>
    private static async Task<double> ZoomedAsync(BoardHand hand, double zoom)
    {
        string drawn = await hand.EvaluateAsync(Drawn);
        for (int turn = 0; turn < 4; turn++)
        {
            double now = double.Parse(await hand.EvaluateAsync("new DOMMatrixReadOnly(document.getElementById('layer').style.transform).a"), CultureInfo.InvariantCulture);
            if (Math.Abs((now / zoom) - 1) < 0.002)
            {
                break;
            }

            await hand.WheelAsync(240, 300, 0, -Math.Log(zoom / now) / 0.002, ctrl: true);
            await hand.RestAsync();
            drawn = await hand.EvaluateAsync(Drawn);
        }

        double pitch = OnTheGrid(drawn);
        double plain = Dot * zoom;
        double expected = plain;
        while (expected < Least)
        {
            expected *= 2;
        }

        while (expected >= Most)
        {
            expected /= 2;
        }

        Assert.True(Math.Abs((pitch / expected) - 1) < 0.005, string.Create(CultureInfo.InvariantCulture, $"At {zoom} the dots should be about {expected} px apart, not {pitch}."));
        return pitch;
    }

    /// <summary>Checks one drawn state: the pitch is 24 px times the zoom stepped by twos into the window, and a dot lies at the view's origin; its pitch.</summary>
    private static double OnTheGrid(string drawn)
    {
        using JsonDocument read = JsonDocument.Parse(drawn);
        double[] at = [.. read.RootElement.EnumerateArray().Select(static one => one.GetDouble())];
        (double zoom, double x, double y, double pitch, double position, double left, double top, double ratio) = (at[0], at[1], at[2], at[3], at[4], at[5], at[6], at[7]);
        string what = string.Create(CultureInfo.InvariantCulture, $"zoom {zoom}, view {x},{y}, pitch {pitch}, dots at {left},{top}");

        // The typed transform keeps its precision. CSS serializes background-size to about six figures.
        const double Slack = 1e-4;
        double plain = Dot * zoom;
        Assert.True(pitch >= Least * (1 - Slack) && pitch < Most * (1 + Slack), "The pitch should lie in the window: " + what);
        double steps = Math.Log2(pitch / plain);
        Assert.True(Math.Abs(steps - Math.Round(steps)) < Slack, "The pitch should step from 24 px times the zoom by twos: " + what);
        if (plain >= Least * (1 + Slack) && plain < Most * (1 - Slack))
        {
            Assert.True(Math.Abs((pitch / plain) - 1) < Slack, "Inside the window the pitch should be 24 px times the zoom: " + what);
        }

        // A dot's centre lies where the layer's tile corner is, half a pitch before its pattern's start; one of them on the view's origin,
        // within the rounding to the display's pixel.
        Assert.True(Math.Abs(position + (pitch / 2)) < 0.001, "The pattern should be set back half a pitch: " + what);
        Assert.InRange(left, -pitch - 1, 0);
        Assert.InRange(top, -pitch - 1, 0);
        // Check the serialized pitch above, then project with the exact zoom step. Multiplying
        // a rounded CSS string by hundreds of tiles would otherwise invent an offset at high zoom.
        double exact = Math.ScaleB(plain, (int)Math.Round(steps));
        double slack = (0.5 / ratio) + 0.001;
        Assert.True(Off(x - left, exact) <= slack && Off(y - top, exact) <= slack, "A dot should lie on the view's origin: " + what);
        return pitch;
    }

    /// <summary>How far <paramref name="distance"/> is from a whole number of <paramref name="pitch"/>.</summary>
    private static double Off(double distance, double pitch)
    {
        double rest = ((distance % pitch) + pitch) % pitch;
        return Math.Min(rest, pitch - rest);
    }
}
