using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Desktop.Tests.Conversation.ConversationTestSession;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>Running tool calls, throughput and sources while the turn is active.</summary>
public sealed class LiveConversationTests
{
    [Fact]
    public async Task Live_tool_calls_show_running_then_done_or_failed_and_a_new_turn_starts_afresh()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId first = TurnId.Parse("trn_0000000000000000000000000000000a");
        TurnId second = TurnId.Parse("trn_0000000000000000000000000000000b");

        // Test data: tool events for the session, and one for another session that must be ignored.
        // While a call only runs, its group has nothing done to say and draws no row: the one live line says what runs (D-P8-65).
        // Each tool event also starts a reread, whose pass may come first (2026-12-11): each change is awaited until it is on screen.
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "read", "started", "notes.txt")));
        await SeenAsync(() => string.Equals(StatusOf(conversation, first), "Reading notes.txt", StringComparison.Ordinal));
        Assert.Equal((0, 1, "Reading notes.txt"), (Turn(conversation, first).Blocks.OfType<WorkBlock>().Count(), Statuses(conversation, first), Status(conversation, first)));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "shell", "started", "dir")));
        await SeenAsync(() => Shown(conversation, first)?.Live.Entries.Sum(static entry => entry.Calls.Count) == 2);
        Assert.Equal(1, Statuses(conversation, first));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "read", "done")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, first, "shell", "failed")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(SessionId.Parse("ses_0000000000000000000000000000000f"), first, "write", "started", "x")));
        await SeenAsync(() => RowsOf(conversation, first) is [_, { State: "Failed" }]);

        // One group of two rows, changed in place: the read kept its path when it ended, and the shell's failure is said in a word. A
        // common command is said by what it does (the session view of 2026-12-03, CommandWords): dir lists files.
        Assert.Equal([("Read notes.txt", ""), ("Listed files", "Failed")], Rows(conversation, first).Select(static row => (row.Text, row.State)));
        Assert.Equal(["Read notes.txt", "Listed files. Failed"], Rows(conversation, first).Select(static row => row.AutomationName), StringComparer.Ordinal);

        // Nothing runs and nothing came from the model since: once the last words were on screen long enough, the line says "Working".
        Turn(conversation, first).Blocks.OfType<StatusBlock>().Single().Tick(TimeProvider.System.GetUtcNow().AddSeconds(1));
        Assert.Equal("Working", Status(conversation, first));

        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, second, "Next")));
        await SeenAsync(() => Shown(conversation, second) is not null);
        TurnViewModel next = conversation.Transcript.Turns.Single(turn => string.Equals(turn.TurnId, TypedId.Format(second), StringComparison.Ordinal));
        Assert.Equal("Next", next.Blocks.OfType<AnswerBlock>().Single().Document.ToString());
        Assert.Empty(next.Blocks.OfType<WorkBlock>());
    }

    [Fact]
    public async Task The_live_rate_is_the_servers_latest_decode_rate_for_the_open_turn_and_a_new_turn_starts_afresh()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId first = TurnId.Parse("trn_0000000000000000000000000000000a");
        TurnId second = TurnId.Parse("trn_0000000000000000000000000000000b");

        // Test data (C18): the server's figures as they stream, and one for another session that must be ignored.
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, first, 7_252, 18_530_290, 1, 0)));
        Assert.Equal(string.Empty, Turn(conversation, first).LiveRate);
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, first, "Hel")));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, first, 7_252, 18_530_290, 285, 6_336_020)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(SessionId.Parse("ses_0000000000000000000000000000000f"), first, 1, 1, 1, 1)));

        Assert.Equal((RateText.PerSecond(285, 6_336_020), "Hel"), (Turn(conversation, first).LiveRate, Turn(conversation, first).Blocks.OfType<AnswerBlock>().Single().Document.ToString()));

        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, second, "Next")));
        Assert.Equal(string.Empty, Turn(conversation, second).LiveRate);
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, second, 0, 0, 10, 250_000)));
        Assert.Equal((RateText.PerSecond(10, 250_000), "Next"), (Turn(conversation, second).LiveRate, Turn(conversation, second).Blocks.OfType<AnswerBlock>().Single().Document.ToString()));
    }

    [Fact]
    public async Task The_live_decode_speed_is_the_sessions_own_and_goes_while_a_prompt_is_read_a_tool_runs_or_the_request_is_sent_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");
        SessionId other = SessionId.Parse("ses_0000000000000000000000000000000f");

        // Test data (D-P8-114): llama.cpp's counters as turn.rate carries them, 40 tokens over a second of decode time; another session's ignored.
        conversation.OnEvent(Event(UiMethods.TurnText, new TurnTextBody(session.SessionId, turn, "Hel")));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 7_252, 18_530_290, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(other, turn, 1, 1, 1_000, 1_000)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 7_252, 18_530_290, 41, 1_000_000)));
        Assert.Equal(string.Empty, conversation.Speed.Text);
        conversation.Speed.Tick();
        Assert.Equal((true, string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{40.0:0.0} tok/s")), (conversation.Speed.IsActive, conversation.Speed.Text));

        // The next request is read: no figure while the prompt is read.
        conversation.OnEvent(Event(UiMethods.TurnActivity, new TurnActivityBody(session.SessionId, turn, TurnActivityStates.Reading, Processed: 10, Total: 100)));
        Assert.Equal((false, string.Empty), (conversation.Speed.IsActive, conversation.Speed.Text));

        // A tool starts, and a retry: each ends the figure at once.
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 41, 1_000_000)));
        Assert.True(conversation.Speed.IsActive);
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "read", "started", "a.txt")));
        await SeenAsync(() => !conversation.Speed.IsActive);
        Assert.False(conversation.Speed.IsActive);
        conversation.OnEvent(Event(UiMethods.TurnRate, new TurnRateBody(session.SessionId, turn, 0, 0, 1, 0)));
        conversation.OnEvent(Event(UiMethods.TurnRetry, new TurnRetryBody(session.SessionId, turn, 2, 0)));
        await SeenAsync(() => Shown(conversation, turn)?.Retrying == true);
        Assert.False(conversation.Speed.IsActive);
    }

    [Fact]
    public async Task A_live_web_call_keeps_its_query_and_gains_its_sources_when_it_is_done()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody session, _) = await SessionAsync(bench, HostBench.Script(ModelScript.Say("Unused.")));
        await using ShellViewModel shell = await ShellAsync(bench);
        ConversationViewModel conversation = await SelectAsync(shell, session);
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000a");
        string pixels = Convert.ToBase64String(new byte[SourceItem.IconSize * SourceItem.IconSize * 4]);

        // Test data (C21): the Host's events for a web call, as the Kernel announces it.
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "web_search", "started", "rust ownership")));
        conversation.OnEvent(Event(UiMethods.TurnTool, new TurnToolBody(session.SessionId, turn, "web_search", "done", Sources: [new Ag1.Contracts.Tools.WebPageSource("https://doc.rust-lang.org/book", "The Book", "doc.rust-lang.org", pixels), new Ag1.Contracts.Tools.WebPageSource("https://e.example/", "E", "e.example")])));

        await SeenAsync(() => RowsOf(conversation, turn).Any(static row => row.Sources.Count > 0));
        WorkRow call = Assert.Single(Rows(conversation, turn));
        Assert.Equal(("Searched the web for “rust ownership”", 2), (call.AutomationName, call.Sources.Count));
        Assert.Equal([true, false], call.Sources.Select(static source => source.HasIcon));
    }
}
