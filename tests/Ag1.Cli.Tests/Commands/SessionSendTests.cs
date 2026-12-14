using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s session send</c> (2026-12-11): the owner's message into a session that exists, through the Host's own <c>prompt.send</c>; the turn
/// prints as <c>ag1s run --prompt</c> prints it, with the decision card's offer under it; a reply typed here answers an open offer in the
/// owner's own words, never as a press of one of its replies, even when the words are a reply's; a session that is not listed, runs a turn
/// or has an active goal is refused with one line.
/// </summary>
public sealed class SessionSendTests
{
    private const string Asking = "The update fixes the crash on start.\n\nShall I install it now?";
    private const string Offer = "{\"question\":\"Install the update now?\",\"explanation\":\"Installing now restarts the app; waiting keeps the crash until 2.1.\",\"choices\":[\"Install now\",\"Wait for 2.1\"]}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_message_prints_its_turn_and_its_offer_and_a_typed_reply_answers_the_offer_in_the_owners_own_words()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string script = HostBench.Script(ModelScript.Say(Asking), ModelScript.Call(("o1", "submit_offer", Offer)), ModelScript.Say("Fine."));
        string session = (await owner.CreateSessionAsync(workspace.WorkspaceId, script)).SessionId.ToString();
        string reply = Path.Combine(bench.NewDirectory("inputs"), "reply.txt");
        await File.WriteAllTextAsync(reply, "Install now", Ct);

        (int asked, ScriptedTerminal first) = await SendAsync(bench, "session", "send", session, "--prompt", "Is there an update?");
        (_, ScriptedTerminal waiting) = await SendAsync(bench, "session", "read", session, "--json");
        (int answered, ScriptedTerminal second) = await SendAsync(bench, "session", "send", session, "--prompt-file", reply);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (asked, answered));
        Assert.Equal(
            Asking + "\n\n--- offer, waiting for the owner\nInstalling now restarts the app; waiting keeps the crash until 2.1.\nInstall the update now?\n  1. Install now\n  2. Wait for 2.1\n\n",
            first.Output);
        Assert.Contains("\"replies\":[\"Install now\",\"Wait for 2.1\"],\"state\":\"open\"}", waiting.Output, StringComparison.Ordinal);
        Assert.Equal("Fine.\n", second.Output);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        TurnId[] turns = [.. events.OfType<TurnStarted>().Select(static started => started.TurnId)];
        Assert.Equal(new OfferAnswered(turns[0], turns[1]), Assert.Single(events.OfType<OfferAnswered>()));
        Assert.Equal(OfferStates.Replied, (await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(SessionId.Parse(session), 2))).Turns[0].Offer!.State);
    }

    [Fact]
    public async Task A_detached_message_ends_the_command_once_its_turn_has_started()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")))).SessionId.ToString();

        (int exit, ScriptedTerminal terminal) = await SendAsync(bench, "session", "send", session, "--prompt", "Go.", "--detach");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Matches($"^(started|ended)  {session}\n", terminal.Output);
    }

    [Fact]
    public async Task A_session_that_is_not_listed_or_a_message_given_twice_or_not_at_all_is_refused_with_one_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string session = (await owner.CreateSessionAsync(workspace.WorkspaceId, null)).SessionId.ToString();
        string unknown = session[..^1] + (session[^1] == '0' ? '1' : '0');

        (int missing, ScriptedTerminal nowhere) = await SendAsync(bench, "session", "send", unknown, "--prompt", "Hello.");
        (int twice, ScriptedTerminal both) = await SendAsync(bench, "session", "send", session, "--prompt", "Hello.", "--prompt-file", "p.txt");
        (int none, ScriptedTerminal neither) = await SendAsync(bench, "session", "send", session);

        Assert.Equal((ExitCodes.Failure, ExitCodes.Usage, ExitCodes.Usage), (missing, twice, none));
        Assert.Equal($"ag1s: there is no session {unknown}. 'ag1s session list --all' shows them.", Assert.Single(nowhere.Errors));
        Assert.Single(both.Errors);
        Assert.Single(neither.Errors);
        Assert.Empty((await bench.EventsAsync()).OfType<TurnStarted>());
    }

    [Theory]
    [InlineData(true, null, "has a turn running")]
    [InlineData(null, "executing", "has an active goal (executing)")]
    [InlineData(null, "planSubmitted", "has an active goal (planSubmitted)")]
    [InlineData(null, "stalled", "has an active goal (stalled)")]
    [InlineData(null, "completed", null)]
    [InlineData(null, "abandoned", null)]
    [InlineData(null, null, null)]
    public void A_session_running_a_turn_or_with_an_active_goal_takes_no_message(bool? busy, string? goal, string? refused)
    {
        SessionId session = SessionId.Parse("ses_00000000000000000000000000000005");
        var info = new SessionInfoBody(session, new WorkspaceId(UInt128.One), "active", false, Busy: busy, Goal: goal);

        string? said = SessionSend.Refusal(session, info);

        if (refused is null)
        {
            Assert.Null(said);
        }
        else
        {
            Assert.Contains($"session {session} {refused}", said, StringComparison.Ordinal);
        }
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> SendAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
