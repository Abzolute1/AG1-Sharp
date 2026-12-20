using System.Globalization;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Providers;
using Ag1.Host;
using Ag1.Host.Egress;
using Ag1.Testing.Models;
using Ag1.Testing.Providers;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Calm;

/// <summary>
/// AC-6.12's calm rendering (plan revision 99, design notes C43). While a 20,000-token reply streams into a
/// conversation the reader has scrolled up in, the first item in view stays where it is, sampled on every UI Automation event. And
/// with motion off, as Windows' "Animation effects" setting turns it off, the app starts no animation; with it on, it does.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class CalmUiTests
{
    private const int Earlier = 8;
    private const int Rounds = 100;
    private const int Pieces = 10;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_a_long_reply_streams_the_first_item_in_view_does_not_move_for_a_reader_who_scrolled_up()
    {
        // The local adapter talks to a loopback fixture server, as AC-5.12's runs do; the reply's stream moves in step with the test:
        // each round is written once the desktop has drawn the one before, and the first item in view is read then.
        using var next = new SemaphoreSlim(0);
        await using var server = new FixtureServer();
        int asked = 0;
        int streamed = 0;
        server.Respond(request => !string.Equals(request.Target, "/v1/chat/completions", StringComparison.Ordinal)
            ? FixtureAnswer.Text(404, "not here")
            : request.Body.Span.IndexOf("Write it all out."u8) >= 0 && Interlocked.Exchange(ref streamed, 1) == 0
                ? LongReply(next)
                : FixtureAnswer.EventStream(SseScript.OpenAi(EarlierAnswer(Interlocked.Increment(ref asked)), "local")));
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        await using DesktopHost host = await DesktopHost.StartAsync(new ProviderComposition(local, new SystemResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]), Ct);
        string session = await host.CreateSessionAsync(transcript: null);
        for (int turn = 1; turn <= Earlier; turn++)
        {
            await host.PromptAsync(session, "Question " + turn.ToString(CultureInfo.InvariantCulture) + ".");
        }

        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_TEST_LAYOUT"] = TraceFile(), ["AG1S_DESKTOP_STREAM_PROBE"] = "1" }, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await ReadUpAsync(app);

        // The reader is not following: "Jump to latest" says so. A reader still within reach of the end follows, as they should (C44).
        await app.ElementAsync("conversation.jump", Ct);
        (string Id, int Top) first = FirstInView(app) ?? throw new InvalidOperationException("Nothing of the conversation is in view.");

        // An owner's client, not the desktop, asks: nothing the desktop sent returns its view to the end.
        // A row outside the repeater's realisation window has no text element to find until the reader returns.
        Element frames = await app.ElementAsync("diagnostics.stream", Ct);
        int length = 0;
        long started = TimeProvider.System.GetTimestamp();
        RecordBatch(0, started);
        Task reply = host.PromptAsync(session, "Write it all out.");
        var samples = new List<(string Id, int Top)?>();
        try
        {
            for (int round = 1; round <= Rounds; round++)
            {
                _ = next.Release();
                for (int piece = 1; piece <= Pieces; piece++)
                {
                    length += Piece(round, piece).Length;
                }

                string drawn = length.ToString(CultureInfo.InvariantCulture);
                _ = await app.Uia.UntilAsync(() => string.Equals(Element.Of(frames.Native).Name, drawn, StringComparison.Ordinal) ? app.Window : null, TimeSpan.FromSeconds(30), "round " + round.ToString(CultureInfo.InvariantCulture) + " drawn", Ct);
                samples.Add(FirstInView(app));
                RecordBatch(round, started);
            }

            _ = next.Release();
            await reply.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        }
        finally
        {
            // If a drawing assertion fails, let the server finish before the host drains the turn.
            if (!reply.IsCompleted)
            {
                _ = next.Release(Rounds + 1);
            }
        }

        _ = await app.Uia.UntilAsync(() => string.Equals(Element.Of(frames.Native).Name, "0", StringComparison.Ordinal) ? app.Window : null, TimeSpan.FromSeconds(60), "the reply's end drawn", Ct);
        samples.Add(FirstInView(app));

        Assert.Equal(Rounds + 1, samples.Count);
        Assert.All(samples, sample => Assert.Equal(first, sample));
        Assert.NotNull(Element.Find(app.Uia, app.Window, "conversation.jump"));
        (await app.ElementAsync("conversation.jump", Ct)).Invoke();
        string ending = string.Create(CultureInfo.InvariantCulture, $"Part {Rounds}, piece {Pieces}:");
        await app.UntilAsync(shown => shown.Any(item => item.AutomationId.StartsWith("conversation.answer.", StringComparison.Ordinal)
            && item.Name.Contains(ending, StringComparison.Ordinal)), "the final paragraph at the bottom", Ct);
    }

    [Theory]
    [InlineData("off", false)]
    [InlineData("on", false)]
    [InlineData("on", true)]
    public async Task With_motion_off_no_animation_starts_and_with_it_on_they_do(string motion, bool reduced)
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(Transcript());
        for (int turn = 1; turn <= Earlier; turn++)
        {
            await host.PromptAsync(session, "Question " + turn.ToString(CultureInfo.InvariantCulture) + ".");
        }

        if (reduced)
        {
            string path = DisplayPreferences.FileIn(host.Options.DataDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "motion.reduced=True\n", Ct);
        }

        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_TEST_LAYOUT"] = TraceFile(), ["AG1S_DESKTOP_MOTION"] = motion }, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // The panel slides in when opened by a click, and Jump to latest fades in when the reader leaves the end (C32).
        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        await app.ElementAsync("details.pane", Ct);
        await ReadUpAsync(app);
        await app.ElementAsync("conversation.jump", Ct);

        string count = (await app.ElementAsync("diagnostics.motion", Ct)).Name;
        if (reduced || string.Equals(motion, "off", StringComparison.Ordinal))
        {
            Assert.Equal("0 animations started", count);
        }
        else
        {
            Assert.Matches("^[1-9][0-9]* animations started$", count);
        }
    }

    private static string TraceFile()
    {
        string directory = Path.Combine(Ag1.Testing.RepositoryPaths.Root, "artifacts", "ui", "scroll");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "layout-" + TimeProvider.System.GetTimestamp().ToString(CultureInfo.InvariantCulture) + ".txt");
    }

    private static void RecordBatch(int round, long start)
    {
        string directory = Path.Combine(Ag1.Testing.RepositoryPaths.Root, "artifacts", "ui", "scroll");
        Directory.CreateDirectory(directory);
        string line = string.Create(CultureInfo.InvariantCulture, $"{round}\t{TimeProvider.System.GetElapsedTime(start).TotalMilliseconds:F0}\n");
        File.AppendAllText(Path.Combine(directory, "stream.tsv"), line);
    }

    /// <summary>The reader scrolls up into the conversation, away from its end.</summary>
    private static async Task ReadUpAsync(DesktopApp app)
    {
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.answer.", StringComparison.Ordinal)), "the conversation", Ct);
        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("conversation.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        _ = await app.Uia.UntilAsync(() => scroll.CurrentVerticallyScrollable != 0 ? app.Window : null, TimeSpan.FromSeconds(30), "a conversation taller than its view", Ct);
        string folder = Path.Combine(Ag1.Testing.RepositoryPaths.Root, "artifacts", "ui", "scroll");
        Directory.CreateDirectory(folder);
        string prefix = Path.Combine(folder, "read-" + TimeProvider.System.GetTimestamp().ToString(CultureInfo.InvariantCulture));
        var frame = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        frame.Save(prefix + ".png");
        string position = string.Create(CultureInfo.InvariantCulture, $"vertical {scroll.CurrentVerticalScrollPercent:F3} height {scroll.CurrentVerticalViewSize:F3}\n");
        await File.WriteAllTextAsync(prefix + ".txt", position, Ct);
        Assert.InRange(scroll.CurrentVerticalScrollPercent, 99.9, 100);
        Assert.Null(Element.Find(app.Uia, app.Window, "conversation.jump"));
        scroll.SetScrollPercent(-1, 30);
        try
        {
            _ = await app.Uia.UntilAsync(() => Math.Abs(scroll.CurrentVerticalScrollPercent - 30) < 1 ? app.Window : null, TimeSpan.FromSeconds(30), "the conversation scrolled up", Ct);
        }
        finally
        {
            string after = string.Create(CultureInfo.InvariantCulture, $"reached {scroll.CurrentVerticalScrollPercent:F3} height {scroll.CurrentVerticalViewSize:F3}\n");
            await File.AppendAllTextAsync(prefix + ".txt", after, Ct);
        }
    }

    /// <summary>The first prompt or answer in the conversation's view, and the top of its rectangle on the screen; null with none.</summary>
    private static (string Id, int Top)? FirstInView(DesktopApp app)
    {
        IReadOnlyList<Element> visible = Element.Visible(app.Uia, app.Window);
        Element? view = visible.FirstOrDefault(static element => string.Equals(element.AutomationId, "conversation.scroll", StringComparison.Ordinal));
        if (view is null)
        {
            return null;
        }

        Windows.Win32.Foundation.RECT bounds = view.Native.CurrentBoundingRectangle;
        return visible
            .Where(static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) || element.AutomationId.StartsWith("conversation.answer.", StringComparison.Ordinal))
            .Select(static element => (element.AutomationId, Rect: element.Native.CurrentBoundingRectangle))
            .Where(item => item.Rect.bottom > bounds.top && item.Rect.top < bounds.bottom)
            .OrderBy(static item => item.Rect.top)
            .Select(static item => ((string, int)?)(item.AutomationId, item.Rect.top))
            .FirstOrDefault();
    }

    /// <summary>Eight earlier answers of several paragraphs, for the motion test.</summary>
    private static string Transcript() => DesktopHost.Script([.. Enumerable.Range(1, Earlier).Select(EarlierAnswer)]);

    /// <summary>An earlier answer of several paragraphs.</summary>
    private static IReadOnlyList<ModelEvent> EarlierAnswer(int turn)
    {
        string paragraph = string.Join(' ', Enumerable.Repeat("This earlier answer says something worth reading, at the length a person writes.", 6));
        return ModelScript.Say("Answer " + turn.ToString(CultureInfo.InvariantCulture) + ".\n\n" + paragraph + "\n\n" + paragraph);
    }

    /// <summary>One piece of the long reply, about 20 tokens; a round's last ends its paragraph.</summary>
    private static string Piece(int round, int piece) =>
        string.Create(CultureInfo.InvariantCulture, $"Part {round}, piece {piece}: the long reply goes on, line by line, and stays where it is. ") + (piece == Pieces ? "\n\n" : string.Empty);

    /// <summary>
    /// The reply of 20,000 tokens: its opening at once, then each round of ten pieces once <paramref name="next"/> lets it, then its
    /// end with the usage the provider reports.
    /// </summary>
    private static FixtureAnswer LongReply(SemaphoreSlim next)
    {
        List<ModelEvent> reply = [.. Enumerable.Range(1, Rounds).SelectMany(static round => Enumerable.Range(1, Pieces).Select(piece => (ModelEvent)new TextDelta(Piece(round, piece))))];
        reply.Add(new Usage(Input: 4_000, Output: 20_000));
        reply.Add(new Stop(StopReason.EndTurn));
        string[] events = [.. SseScript.OpenAi(reply, "local").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(static one => one + "\n\n")];
        string[] chunks =
        [
            events[0],
            .. Enumerable.Range(0, Rounds).Select(round => string.Concat(events.Skip(1 + (round * Pieces)).Take(Pieces))),
            string.Concat(events.Skip(1 + (Rounds * Pieces))),
        ];
        return FixtureAnswer.EventStream(chunks) with { BeforeChunk = (index, cancellationToken) => index == 0 ? Task.CompletedTask : next.WaitAsync(cancellationToken) };
    }
}
