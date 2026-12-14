using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// The goal bodies of plan revisions 165 and 171 on the wire (<see cref="IpcJsonContext"/>, rows D-P8-87 and D-P8-93): <c>goal.start</c>
/// with and without budgets, <c>goal.read</c>'s request and answer under the member names the desktop expects, an answer with no goal,
/// one from a Host before the turn count, and the session list's goal phase. <c>goal.read</c> is a read, open to automation.
/// </summary>
public sealed class GoalWireTests
{
    private static readonly SessionId Session = new(0x60a1);

    [Fact]
    public void A_goal_start_carries_its_budgets_when_chosen_and_leaves_them_out_otherwise()
    {
        var chosen = new GoalStartBody(Session, "Ship the parser", ["the tests pass"], GoalModes.Direct, Budgets: new GoalBudgetBody(20_000_000, 57_600_000, 5_000, 3_000));

        (string written, GoalStartBody read) = RoundTrip(chosen, IpcJsonContext.Default.GoalStartBody);
        string plain = JsonSerializer.Serialize(new GoalStartBody(Session, "Ship the parser"), IpcJsonContext.Default.GoalStartBody);

        Assert.Equal(chosen.Budgets, read.Budgets);
        Assert.Contains("\"budgets\":{\"tokens\":20000000,\"wallClockMs\":57600000,\"toolCalls\":5000,\"modelRequests\":3000}", written, StringComparison.Ordinal);
        Assert.DoesNotContain("budgets", plain, StringComparison.Ordinal);
        Assert.Null(JsonSerializer.Deserialize(plain, IpcJsonContext.Default.GoalStartBody)!.Budgets);
    }

    [Fact]
    public void A_goal_start_carries_non_negotiable_requirements_with_their_proof_verifier()
    {
        var start = new GoalStartBody(
            Session,
            "Ship the puzzles",
            Requirements: [new GoalRequirementBody("puzzles", "Use the checked corpus.", "dotnet.test")]);

        (string written, GoalStartBody read) = RoundTrip(start, IpcJsonContext.Default.GoalStartBody);

        Assert.Equal(start.Requirements, read.Requirements);
        Assert.Contains("\"requirements\":[{\"id\":\"puzzles\",\"text\":\"Use the checked corpus.\",\"verifierId\":\"dotnet.test\"}]", written, StringComparison.Ordinal);
    }

    [Fact]
    public void A_goals_state_reads_back_whole_under_the_names_the_desktop_expects()
    {
        var at = new DateTimeOffset(2026, 12, 4, 21, 0, 0, TimeSpan.Zero);
        var status = new GoalStatusBody(new GoalStateBody(
            "Ship the parser",
            ["the tests pass"],
            GoalModes.Direct,
            "stalled",
            new GoalBudgetBody(2_000_000, 14_400_000, 500, 300),
            new GoalBudgetBody(1_200, 60_000, 3, 300),
            ClockRunning: false,
            TurnOpen: false,
            [new GoalVerifierBody("dotnet.test", "test", "passed", at, Stale: true), new GoalVerifierBody("dotnet.build", "build", "notRun")],
            at,
            StallReason: "budgetExhausted",
            Turns: 7,
            LastTurn: "failed"));

        (string written, GoalStatusBody read) = RoundTrip(status, IpcJsonContext.Default.GoalStatusBody);

        Assert.Equal(status.Goal! with { Criteria = read.Goal!.Criteria, Verifiers = read.Goal.Verifiers }, read.Goal);
        Assert.Equal(status.Goal.Criteria, read.Goal.Criteria);
        Assert.Equal(status.Goal.Verifiers, read.Goal.Verifiers);
        foreach (string member in (string[])["\"objective\":", "\"phase\":\"stalled\"", "\"limits\":", "\"spent\":", "\"clockRunning\":false", "\"turnOpen\":false", "\"verifiers\":", "\"stale\":true", "\"atUtc\":", "\"startedUtc\":", "\"stallReason\":\"budgetExhausted\"", "\"turns\":7", "\"lastTurn\":\"failed\""])
        {
            Assert.Contains(member, written, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("endedUtc", written, StringComparison.Ordinal);
    }

    [Fact]
    public void A_session_without_a_goal_and_an_answer_without_the_turn_count_both_read()
    {
        Assert.Null(JsonSerializer.Deserialize("{}", IpcJsonContext.Default.GoalStatusBody)!.Goal);
        const string older = """
            {"goal":{"objective":"x","criteria":[],"mode":"direct","phase":"executing","limits":{"tokens":1,"wallClockMs":1,"toolCalls":1,"modelRequests":1},
            "spent":{"tokens":0,"wallClockMs":0,"toolCalls":0,"modelRequests":0},"clockRunning":true,"turnOpen":true,"verifiers":[],"startedUtc":"2026-12-04T21:00:00+00:00"}}
            """;

        GoalStateBody read = JsonSerializer.Deserialize(older, IpcJsonContext.Default.GoalStatusBody)!.Goal!;

        Assert.Equal((0, (string?)null), (read.Turns, read.LastTurn));
        Assert.Equal(("goal.read", "{\"sessionId\":\"" + TypedId.Format(Session) + "\"}"), (UiMethods.GoalRead, JsonSerializer.Serialize(new GoalReadBody(Session), IpcJsonContext.Default.GoalReadBody)));
        Assert.DoesNotContain(UiMethods.GoalRead, UiMethods.OwnerOnly, StringComparer.Ordinal);
    }

    [Fact]
    public void Continuing_an_executing_goal_is_an_owner_only_wire_method()
    {
        Assert.Equal("goal.continue", UiMethods.GoalContinue);
        Assert.Contains(UiMethods.GoalContinue, UiMethods.OwnerOnly, StringComparer.Ordinal);
    }

    [Fact]
    public void The_owners_message_to_a_goal_is_an_owner_only_method_and_a_resume_or_continue_without_one_reads_as_before()
    {
        string session = TypedId.Format(Session);

        Assert.Equal("goal.say", UiMethods.GoalSay);
        Assert.Contains(UiMethods.GoalSay, UiMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Equal("{\"sessionId\":\"" + session + "\",\"text\":\"Use the blue folder.\"}", JsonSerializer.Serialize(new GoalSayBody(Session, "Use the blue folder."), IpcJsonContext.Default.GoalSayBody));
        Assert.Equal(new TurnId(0x60a1), JsonSerializer.Deserialize(JsonSerializer.Serialize(new GoalSayResultBody(new TurnId(0x60a1)), IpcJsonContext.Default.GoalSayResultBody), IpcJsonContext.Default.GoalSayResultBody)!.TurnId);

        // A continue's body without a message is the session reference it always was; a resume's leaves the message out.
        Assert.Equal(JsonSerializer.Serialize(new SessionRefBody(Session), IpcJsonContext.Default.SessionRefBody), JsonSerializer.Serialize(new GoalContinueBody(Session), IpcJsonContext.Default.GoalContinueBody));
        Assert.Null(JsonSerializer.Deserialize("{\"sessionId\":\"" + session + "\"}", IpcJsonContext.Default.GoalContinueBody)!.Say);
        Assert.DoesNotContain("say", JsonSerializer.Serialize(new GoalResumeBody(Session), IpcJsonContext.Default.GoalResumeBody), StringComparison.Ordinal);
        Assert.Equal("Go on.", JsonSerializer.Deserialize(JsonSerializer.Serialize(new GoalResumeBody(Session, Say: "Go on."), IpcJsonContext.Default.GoalResumeBody), IpcJsonContext.Default.GoalResumeBody)!.Say);
    }

    [Fact]
    public void The_session_list_gives_each_sessions_latest_goal_phase_and_leaves_it_out_without_one()
    {
        var listed = new SessionInfoBody(Session, new WorkspaceId(0x60a1), "active", Tainted: false, Goal: "executing");
        SessionInfoBody info = JsonSerializer.Deserialize(JsonSerializer.Serialize(listed, IpcJsonContext.Default.SessionInfoBody), IpcJsonContext.Default.SessionInfoBody)!;

        Assert.Equal("executing", info.Goal);
        Assert.DoesNotContain("\"goal\"", JsonSerializer.Serialize(info with { Goal = null }, IpcJsonContext.Default.SessionInfoBody), StringComparison.Ordinal);
    }

    [Fact]
    public void A_turn_the_harness_started_says_which_goal_turn_it_is_and_one_without_the_field_reads_as_the_owners()
    {
        Sha256Digest digest = Sha256Digest.Compute("1"u8);
        var turn = new TurnId(0x60a1);
        var harness = new TurnStarted(turn, digest, 12, digest, new PolicyRevision(digest), GoalTurn: 3);
        var owner = harness with { GoalTurn = null };

        string written = Encoding.UTF8.GetString(EventRegistry.Encode(harness));
        string plain = Encoding.UTF8.GetString(EventRegistry.Encode(owner));
        var read = (TurnStarted)EventRegistry.Decode(EventTypes.TurnStarted, EventRegistry.DescriptorOf(harness).SchemaVersion, Encoding.UTF8.GetBytes(written));
        var older = (TurnStarted)EventRegistry.Decode(EventTypes.TurnStarted, EventRegistry.DescriptorOf(owner).SchemaVersion, Encoding.UTF8.GetBytes(plain));

        // Plan revision 171: the field is the journal's own record of whose turn it is; a journal written before it reads unchanged.
        Assert.Equal((harness, owner), (read, older));
        Assert.Contains("\"goalTurn\":3", written, StringComparison.Ordinal);
        Assert.DoesNotContain("goalTurn", plain, StringComparison.Ordinal);

        var body = new ConversationTurnBody(turn, 9, "[From the harness, not the owner] Go on.", PromptTruncated: false, [], GoalTurn: 3);
        (string wire, ConversationTurnBody back) = RoundTrip(body, IpcJsonContext.Default.ConversationTurnBody);
        Assert.Equal(3, back.GoalTurn);
        Assert.Contains("\"goalTurn\":3", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("goalTurn", JsonSerializer.Serialize(body with { GoalTurn = null }, IpcJsonContext.Default.ConversationTurnBody), StringComparison.Ordinal);
    }

    private static (string Written, T Read) RoundTrip<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        string written = JsonSerializer.Serialize(value, info);
        T read = JsonSerializer.Deserialize(written, info)!;
        Assert.Equal(written, JsonSerializer.Serialize(read, info));
        return (written, read);
    }
}
