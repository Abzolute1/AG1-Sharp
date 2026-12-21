using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Evidence;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>
/// The transcript scrolls from its top to its end without being sent back (the owner's report of 2026-12-04: "I keep getting bounced up
/// at a certain point with no ability to scroll past that point"; plan revision 149). Each shape of <see cref="TranscriptShapes"/> is opened
/// in an unseen window at the owner's size, idle and with a turn running whose answer grows, and the debug build's scroll recorder
/// (<c>ScrollProbe</c>) steps it down from the top: at once, animated a step at a time, and as a fast wheel's overlapping steps. The view
/// must never go back, every step must move what the reader sees by what was asked, and it must end at the end with the last block in
/// view. With a turn running, a reader put in the middle sees nothing move while the answer grows, and one who jumps to the latest stays
/// at the end and follows (C32). Each run's frames and times are kept in <c>artifacts/ui/scroll</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class TranscriptScrollTests
{
    /// <summary>The debug build's switch for the scroll recorder.</summary>
    private const string ScrollProbeVariable = "AG1S_DESKTOP_SCROLL_PROBE";

    private static readonly string[] Modes = ["jump 90 600", "animated 240 300", "wheel 100 600"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, bool> Shapes() => new()
    {
        { "owner", false },
        { "owner", true },
        { "mixed", false },
        { "mixed", true },
        { "tall", false },
        { "tall", true },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_transcript_scrolls_from_its_top_to_its_end_and_never_goes_back(string shape, bool running)
    {
        IReadOnlyList<ConversationTurnBody> turns = TranscriptShapes.Turns(shape, running);
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy && !running ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]));
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody(turns, More: false));
        });
        SessionBoardTests.Board(host.DataDirectory, 2000, 1100);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, new Dictionary<string, string>(StringComparer.Ordinal) { [ScrollProbeVariable] = "1" }, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.", StringComparison.Ordinal) && !element.AutomationId.StartsWith("conversation.scroll", StringComparison.Ordinal) && !element.AutomationId.StartsWith("conversation.transcript", StringComparison.Ordinal)), "the transcript", Ct);

        // The recorder is driven through files, not automation; with no client watching the whole tree, the frames are the reader's.
        app.Uia.Unwatch(app.Window);
        string prefix = shape + (running ? "-running-" : "-idle-");
        var found = new List<string>();
        foreach (string mode in Modes)
        {
            found.Add(await RecordAsync(host, scene, turns, running, prefix + mode.Split(' ')[0], mode));
        }

        Assert.All(found, static line => Assert.Contains("reached=True", line, StringComparison.Ordinal));
        Assert.All(found, static line => Assert.Contains(" decreases=0 ", line, StringComparison.Ordinal));
        Assert.All(found, static line => Assert.Contains(" backMoves=0 ", line, StringComparison.Ordinal));
        foreach (string line in found)
        {
            Assert.True(line.Contains(" stepErrors=0 ", StringComparison.Ordinal), line);
        }

        if (running)
        {
            string middle = await RecordAsync(host, scene, turns, running, prefix + "hold-middle", "hold 0.4 500");
            Assert.Contains(" drift=0.0 ", middle, StringComparison.Ordinal);
            Assert.Contains(" following=False ", middle, StringComparison.Ordinal);
            string end = await RecordAsync(host, scene, turns, running, prefix + "hold-end", "hold 1 500");
            Assert.Contains(" endGap=0.0 ", end, StringComparison.Ordinal);
            Assert.Contains(" following=True ", end, StringComparison.Ordinal);
        }
    }

    /// <summary>Stress the last three overlapping wheel steps as new lines arrive at different rates.</summary>
    [Fact]
    public async Task Wheel_at_the_end_of_a_growing_answer()
    {
        string shape = "owner";
        bool running = true;
        IReadOnlyList<ConversationTurnBody> turns = TranscriptShapes.Turns(shape, running);
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy && !running ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]));
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody(turns, More: false));
        });
        SessionBoardTests.Board(host.DataDirectory, 2000, 1100);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, new Dictionary<string, string>(StringComparer.Ordinal) { [ScrollProbeVariable] = "1" }, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.", StringComparison.Ordinal) && !element.AutomationId.StartsWith("conversation.scroll", StringComparison.Ordinal) && !element.AutomationId.StartsWith("conversation.transcript", StringComparison.Ordinal)), "the transcript", Ct);

        // The recorder is driven through files, not automation; with no client watching the whole tree, the frames are the reader's.
        app.Uia.Unwatch(app.Window);
        var results = new List<string>();
        int[] rates = [150, 150, 150, 90, 105, 120, 75, 90, 80, 150];
        for (int pass = 0; pass < rates.Length; pass++)
        {
            string name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"tail-{pass}");
            results.Add(await RecordAsync(host, scene, turns, running, name, "wheel 100 600", rates[pass]));
        }

        foreach (string line in results)
        {
            Assert.True(line.Contains("reached=True", StringComparison.Ordinal) &&
                line.Contains(" decreases=0 ", StringComparison.Ordinal) &&
                line.Contains(" backMoves=0 ", StringComparison.Ordinal) &&
                line.Contains(" stepErrors=0 ", StringComparison.Ordinal) &&
                line.Contains(" followsEnd=True ", StringComparison.Ordinal), line);
        }
    }

    /// <summary>Has the recorder run <paramref name="command"/> as <paramref name="name"/>, growing the open turn's answer meanwhile; returns its summary.</summary>
    private static async Task<string> RecordAsync(ScriptedHost host, BoardScene scene, IReadOnlyList<ConversationTurnBody> turns, bool running, string name, string command, int interval = 150)
    {
        string folder = Path.Combine(host.DataDirectory, "scroll-probe");
        string kept = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "scroll");
        Directory.CreateDirectory(kept);
        await File.WriteAllTextAsync(Path.Combine(folder, "command.txt.part"), name + " " + command, Ct);
        File.Move(Path.Combine(folder, "command.txt.part"), Path.Combine(folder, "command.txt"));
        string done = Path.Combine(folder, name + ".done");
        int words = 0;
        long started = TimeProvider.System.GetTimestamp();
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        while (!File.Exists(done) && await tick.WaitForNextTickAsync(Ct))
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromMinutes(8), "The scroll recorder's run " + name + " did not end.");
            if (running)
            {
                // The open turn's answer grows while the reader scrolls, as a model's does.
                await host.SendAsync(UiMethods.TurnText, new TurnTextBody(scene.Tidy, TranscriptShapes.OpenTurn(turns), " " + TranscriptShapes.Words(1 + (words++ % 9))));
            }
        }

        string summary = await File.ReadAllTextAsync(done, Ct);
        File.Copy(Path.Combine(folder, name + ".tsv"), Path.Combine(kept, name + ".tsv"), overwrite: true);
        File.Copy(Path.Combine(folder, name + ".times"), Path.Combine(kept, name + ".times"), overwrite: true);
        await File.WriteAllTextAsync(Path.Combine(kept, name + ".txt"), summary, Ct);
        return name + ": " + summary;
    }
}
