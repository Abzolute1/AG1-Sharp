using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The polish pass of 2026-12-03, item 16, by measurement: a session of 20 turns holding 2,000 calls in 200 groups and 200 answers,
/// served by a scripted Host, is scrolled end to end through UI Automation, as a reader's wheel would; and Settings is opened from the
/// sidebar. The times are written beside the captures in <c>artifacts/ui/session-v11/long-transcript.txt</c>; the test holds them to
/// generous ceilings, so that it catches a view that stops virtualizing, not a busy machine.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class LongTranscriptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_transcript_of_two_thousand_steps_scrolls_end_to_end_and_Settings_opens_at_once()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody([.. Enumerable.Range(0, 20).Select(Turn)], More: false));
        });
        SessionBoardTests.Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (long WorkingSet, long Private) before = app.Memory();
        double open = 0;
        await SessionBoardTests.Shown(app, host, async () =>
        {
            long selected = TimeProvider.System.GetTimestamp();
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.work.", StringComparison.Ordinal)), "the work groups", Ct);
            open = TimeProvider.System.GetElapsedTime(selected).TotalMilliseconds;
        });
        (long WorkingSet, long Private) opened = app.Memory();

        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("conversation.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        var jumps = new List<double>();
        Assert.NotEqual(0, scroll.CurrentVerticallyScrollable);

        // Each jump goes to the far end from where the transcript stands, so that every one moves it.
        bool atEnd = scroll.CurrentVerticalScrollPercent > 50;
        for (int pass = 0; pass < 6; pass++)
        {
            double to = (pass % 2 == 0) == atEnd ? 0 : 100;
            double from = scroll.CurrentVerticalScrollPercent;
            long started = TimeProvider.System.GetTimestamp();
            scroll.SetScrollPercent(-1, to);

            // A virtualized list grows its extent as it draws, so the jump counts once it has moved most of the way.
            _ = await app.Uia.UntilAsync(() => Math.Abs(scroll.CurrentVerticalScrollPercent - from) > 50 ? app.Window : null, TimeSpan.FromSeconds(30), "the transcript scrolled", Ct);
            jumps.Add(TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
        }

        (long WorkingSet, long Private) scrolled = app.Memory();
        SessionBoardTests.Keep(app, "long-transcript", settled: false);
        long opening = TimeProvider.System.GetTimestamp();
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        await app.ElementAsync("settings.title", Ct);
        double settings = TimeProvider.System.GetElapsedTime(opening).TotalMilliseconds;

        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "session-v11");
        Directory.CreateDirectory(directory);
        await File.WriteAllLinesAsync(
            Path.Combine(directory, "long-transcript.txt"),
            [
                string.Create(CultureInfo.InvariantCulture, $"end-to-end scroll jumps (ms): {string.Join(", ", jumps.Select(static ms => ms.ToString("F0", CultureInfo.InvariantCulture)))}"),
                string.Create(CultureInfo.InvariantCulture, $"Settings opened, title shown (ms): {settings:F0}"),
                string.Create(CultureInfo.InvariantCulture, $"session opened, first work group shown (ms): {open:F0}"),
                string.Create(CultureInfo.InvariantCulture, $"memory, working set / private (MB): launched {Megabytes(before)}, opened {Megabytes(opened)}, scrolled end to end {Megabytes(scrolled)}"),
            ],
            Ct);
        Assert.All(jumps, static ms => Assert.True(ms < 3_000, $"A jump took {ms:F0} ms."));
        Assert.True(settings < 3_000, $"Settings took {settings:F0} ms to show its title.");
    }

    private static string Megabytes((long WorkingSet, long Private) memory) =>
        string.Create(CultureInfo.InvariantCulture, $"{memory.WorkingSet / 1_048_576.0:F0} / {memory.Private / 1_048_576.0:F0}");

    /// <summary>Turn <paramref name="index"/>: ten answers, each a paragraph and ten reads after it.</summary>
    private static ConversationTurnBody Turn(int index) => new(
        TurnId.New(new UuidV7IdSource(TimeProvider.System)),
        100 + (index * 100),
        string.Create(CultureInfo.InvariantCulture, $"Step {index + 1}: read the next ten notes and say what changed."),
        PromptTruncated: false,
        [.. Enumerable.Range(1, 10).Select(request => BoardScene.Answer(
            request,
            string.Create(CultureInfo.InvariantCulture, $"Part {request} of step {index + 1}: the notes read so far are in order, and nothing was dropped."),
            [.. Enumerable.Range(1, 10).Select(call => (
                string.Create(CultureInfo.InvariantCulture, $"c{request}-{call}"),
                "read",
                string.Create(CultureInfo.InvariantCulture, $"notes/{index:00}-{request:00}-{call:00}.md"),
                string.Create(CultureInfo.InvariantCulture, $$"""{"path":"notes/{{index:00}}-{{request:00}}-{{call:00}}.md"}"""),
                "done"))]))],
        Outcome: Ag1.Contracts.Events.TurnOutcome.EndTurn,
        EndedSeq: 199 + (index * 100),
        ElapsedMs: 60_000);
}
