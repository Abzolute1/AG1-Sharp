using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// The owner's hand on the mockup board, through the debug build's probe (<c>BoardProbe</c>, switched on by
/// <see cref="Variable"/>): each gesture is the browser's own input events given to the page, so no pointer moves and no key reaches the
/// desktop; reads are scripts run in the board's top document; pictures are the browser's own, of the pane or of one frame.
/// </summary>
internal sealed class BoardHand(string dataDirectory)
{
    /// <summary>The debug build's switch for the probe.</summary>
    public const string Variable = "AG1S_DESKTOP_BOARD_PROBE";

    private const int Ctrl = 2;

    private readonly string _folder = Path.Combine(dataDirectory, "board-probe");
    private int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Runs the DevTools method <paramref name="method"/> on the page; its answer as JSON.</summary>
    public async Task<string> CallAsync(string method, string parameters)
    {
        Directory.CreateDirectory(_folder);
        string name = (++_calls).ToString("D5", CultureInfo.InvariantCulture);
        string part = Path.Combine(_folder, name + ".part");
        await File.WriteAllTextAsync(part, method + "\n" + parameters, Ct);
        File.Move(part, Path.Combine(_folder, name + ".call"));
        string answer = Path.Combine(_folder, name + ".answer");
        long started = TimeProvider.System.GetTimestamp();
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        while (!File.Exists(answer) && await tick.WaitForNextTickAsync(Ct))
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(30), "The board's probe did not answer " + method + ".");
        }

        // The answer is moved into place whole, but another process (a scanner, the indexer) may still hold it for a moment.
        string text;
        while (true)
        {
            try
            {
                text = await File.ReadAllTextAsync(answer, Ct);
                File.Delete(answer);
                break;
            }
            catch (IOException) when (TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(30))
            {
                _ = await tick.WaitForNextTickAsync(Ct);
            }
        }

        Assert.False(text.StartsWith("error:", StringComparison.Ordinal), method + ": " + text);
        return text;
    }

    /// <summary>The value of <paramref name="expression"/> in the board's top document, awaited, as JSON text.</summary>
    public async Task<string> EvaluateAsync(string expression)
    {
        string answer = await CallAsync("Runtime.evaluate", Json(w =>
        {
            w.WriteString("expression", expression);
            w.WriteBoolean("awaitPromise", true);
            w.WriteBoolean("returnByValue", true);
        }));
        using JsonDocument document = JsonDocument.Parse(answer);
        JsonElement result = document.RootElement.GetProperty("result");
        Assert.False(document.RootElement.TryGetProperty("exceptionDetails", out JsonElement thrown), "The board's script threw: " + thrown.ToString());
        return result.TryGetProperty("value", out JsonElement value) ? value.GetRawText() : "null";
    }

    /// <summary>Waits until <paramref name="expression"/> is true in the board's top document.</summary>
    public async Task UntilAsync(string expression, string what, TimeSpan? most = null)
    {
        long started = TimeProvider.System.GetTimestamp();
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (!string.Equals(await EvaluateAsync("Boolean(" + expression + ")"), "true", StringComparison.Ordinal))
        {
            if (TimeProvider.System.GetElapsedTime(started) >= (most ?? TimeSpan.FromSeconds(30)))
            {
                Assert.Fail("The board never showed " + what + "; its page is " + await EvaluateAsync("innerWidth + ' by ' + innerHeight") + ".");
            }

            _ = await tick.WaitForNextTickAsync(Ct);
        }
    }

    /// <summary>Where a frame is drawn in the pane: its left, top, width and height in the page's pixels.</summary>
    public async Task<(double X, double Y, double Width, double Height)> FrameAsync(string file)
    {
        string box = await EvaluateAsync($"(() => {{ const r = document.querySelector('.frame[data-file=\"{file}\"]').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; }})()");
        double[] at = Numbers(box);
        return (at[0], at[1], at[2], at[3]);
    }

    /// <summary>Clicks a visible piece of the empty board, outside every frame and toolbar.</summary>
    public async Task ClickBackgroundAsync()
    {
        string point = await EvaluateAsync("""
            (() => {
              for (let inset = 8; inset < Math.min(innerHeight, innerWidth) / 2; inset += 16) {
                for (const y of [innerHeight - inset, inset]) {
                  for (const x of [inset, innerWidth - inset]) {
                    const target = document.elementFromPoint(x, y);
                    if (target && (target.id === 'board' || target.id === 'layer')) return [x, y];
                  }
                }
              }
              return [];
            })()
            """);
        double[] at = Numbers(point);
        Assert.True(at.Length == 2, "No empty area of the board was visible for the background click.");
        await ClickAsync(at[0], at[1]);
    }

    /// <summary>A click of the left button at a point of the pane; two for a double click.</summary>
    public async Task ClickAsync(double x, double y, int count = 1)
    {
        await MouseAsync("mouseMoved", x, y, "none", 0, 0);
        for (int click = 1; click <= count; click++)
        {
            await MouseAsync("mousePressed", x, y, "left", 1, click);
            await MouseAsync("mouseReleased", x, y, "left", 0, click);
        }
    }

    /// <summary>A drag of the left button, in <paramref name="steps"/> moves, as a hand's.</summary>
    public async Task DragAsync(double fromX, double fromY, double toX, double toY, int steps = 12, int modifiers = 0)
    {
        await MouseAsync("mouseMoved", fromX, fromY, "none", 0, 0, modifiers);
        await MouseAsync("mousePressed", fromX, fromY, "left", 1, 1, modifiers);
        for (int step = 1; step <= steps; step++)
        {
            double share = (double)step / steps;
            await MouseAsync("mouseMoved", fromX + ((toX - fromX) * share), fromY + ((toY - fromY) * share), "left", 1, 0, modifiers);
            await EvaluateAsync("new Promise((done) => requestAnimationFrame(() => done(1)))");
        }

        await MouseAsync("mouseReleased", toX, toY, "left", 0, 1, modifiers);
    }

    /// <summary>A turn of the wheel at a point; with Ctrl it zooms.</summary>
    public Task WheelAsync(double x, double y, double deltaX, double deltaY, bool ctrl = false) => CallAsync("Input.dispatchMouseEvent", Json(w =>
    {
        w.WriteString("type", "mouseWheel");
        w.WriteNumber("x", x);
        w.WriteNumber("y", y);
        w.WriteNumber("deltaX", deltaX);
        w.WriteNumber("deltaY", deltaY);
        w.WriteNumber("modifiers", ctrl ? Ctrl : 0);
    }));

    /// <summary>A key pressed and let go, to the page; <paramref name="modifiers"/> as DevTools counts them (Ctrl 2, Shift 8).</summary>
    public async Task KeyAsync(string key, string code, int keyCode, string? text = null, int modifiers = 0)
    {
        foreach (string type in (string[])[text is null ? "rawKeyDown" : "keyDown", "keyUp"])
        {
            _ = await CallAsync("Input.dispatchKeyEvent", Json(w =>
            {
                w.WriteString("type", type);
                w.WriteString("key", key);
                w.WriteString("code", code);
                w.WriteNumber("windowsVirtualKeyCode", keyCode);
                w.WriteNumber("modifiers", modifiers);
                if (text is not null && type.StartsWith("keyDown", StringComparison.Ordinal))
                {
                    w.WriteString("text", text);
                }
            }));
        }
    }

    /// <summary>
    /// A picture of one frame alone, as large as the pane shows it whole: the frame is selected, the board brings it close (key F, up to
    /// 200%), the frame's part of the pane is taken as the browser drew it, and the board fits everything again (key 0). A frame is taken
    /// only while all of it is in the pane. This is the owner's view of one frame; the model's picture of a frame is the preview tool's
    /// (plan revision 183), taken at the frame's own size whatever the zoom.
    /// </summary>
    public async Task FrameShotAsync(string path, string file)
    {
        (double x, double y, double width, double height) = await FrameAsync(file);
        await ClickAsync(x + (width / 2), y + (height / 2));
        await UntilAsync($"document.querySelector('.label.selected') && document.querySelector('.label.selected').dataset.file === '{file}'", "the frame selected");
        await KeyAsync("f", "KeyF", 0x46, "f");
        await RestAsync();
        await ShotAsync(path, await FrameAsync(file));
        await KeyAsync("0", "Digit0", 0x30, "0");
        await RestAsync();
    }

    /// <summary>Waits until the surface has stood still for a third of a second, its gesture or animation over.</summary>
    public async Task RestAsync()
    {
        const string Rest = """
            new Promise((done) => {
              const layer = document.getElementById('layer');
              let last = '';
              let since = performance.now();
              const tick = () => {
                const now = layer.style.transform + '|' + layer.classList.contains('moving');
                if (now !== last) { last = now; since = performance.now(); }
                if (performance.now() - since > 330 && !layer.classList.contains('moving')) done(true); else requestAnimationFrame(tick);
              };
              tick();
            })
            """;
        Assert.Equal("true", await EvaluateAsync(Rest));
    }

    /// <summary>A picture of the pane, or of the part <paramref name="clip"/> drawn at <paramref name="scale"/>, saved as a PNG file.</summary>
    public async Task ShotAsync(string path, (double X, double Y, double Width, double Height)? clip = null, double scale = 1)
    {
        string answer = await CallAsync("Page.captureScreenshot", Json(w =>
        {
            w.WriteString("format", "png");
            if (clip is { } part)
            {
                w.WriteStartObject("clip");
                w.WriteNumber("x", part.X);
                w.WriteNumber("y", part.Y);
                w.WriteNumber("width", part.Width);
                w.WriteNumber("height", part.Height);
                w.WriteNumber("scale", scale);
                w.WriteEndObject();
            }
        }));
        using JsonDocument document = JsonDocument.Parse(answer);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(document.RootElement.GetProperty("data").GetString()!), Ct);
    }

    private Task<string> MouseAsync(string type, double x, double y, string button, int buttons, int clickCount, int modifiers = 0) => CallAsync("Input.dispatchMouseEvent", Json(w =>
    {
        w.WriteString("type", type);
        w.WriteNumber("x", x);
        w.WriteNumber("y", y);
        w.WriteString("button", button);
        w.WriteNumber("buttons", buttons);
        w.WriteNumber("clickCount", clickCount);
        w.WriteNumber("modifiers", modifiers);
    }));

    private static double[] Numbers(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(static one => one.GetDouble())];
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
