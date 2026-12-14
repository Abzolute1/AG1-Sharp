using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Verification covers the projections of journal schema 3 as it covers the older ones: a turn, taint or policy
/// row that the events do not imply is noticed, and the lookups the kernel resumes from read what the events say.
/// </summary>
public sealed class TurnAndPolicyVerifyTests
{
    private static readonly Sha256Digest Digest = Sha256Digest.Compute("verify"u8);
    private static readonly TurnId Turn = new(0x51);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Turn_taint_and_policy_rows_that_differ_from_the_events_are_noticed()
    {
        using TempJournal journal = TempJournal.Create();
        SessionId session = await BuildAsync(journal);
        JournalAssert.Valid(journal);
        using var tamper = new Tamper(journal);

        tamper.SetTurnRequests(Turn.ToString(), 3);
        JournalVerification turns = journal.Verify();
        tamper.SetTurnRequests(Turn.ToString(), 0);
        tamper.SetSessionTainted(session.ToString(), tainted: false);
        JournalVerification taint = journal.Verify();
        tamper.SetSessionTainted(session.ToString(), tainted: true);
        tamper.SetPolicyMode("Autonomous");
        JournalVerification mode = journal.Verify();
        tamper.SetPolicyMode("Interactive");
        JournalVerification restored = journal.Verify();
        tamper.SetPolicyRuleKey("shell");
        JournalVerification rule = journal.Verify();

        Assert.Equal(ErrorCodes.ProjectionMismatch, turns.FailureCode);
        Assert.Contains("table turns differs", turns.Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ProjectionMismatch, taint.FailureCode);
        Assert.Contains("table sessions differs", taint.Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ProjectionMismatch, mode.FailureCode);
        Assert.Contains("table policy differs", mode.Detail, StringComparison.Ordinal);
        Assert.True(restored.IsValid, restored.Detail);
        Assert.Equal(ErrorCodes.ProjectionMismatch, rule.FailureCode);
        Assert.Contains("table policy_rules differs", rule.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Statistics_count_turns_and_policy_rules()
    {
        using TempJournal journal = TempJournal.Create();
        await BuildAsync(journal);

        await using JournalReader reader = journal.OpenReader();
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);

        Assert.Equal(2, statistics.Turns);
        Assert.Equal(1, statistics.PolicyRules);
        Assert.Equal(2, statistics.Sessions);
    }

    [Fact]
    public async Task An_operation_is_found_by_its_idempotency_key_and_sessions_are_listed_in_identifier_order()
    {
        using TempJournal journal = TempJournal.Create();
        Sha256Digest key = Sha256Digest.Compute("the key"u8);
        SessionScript first;
        SessionScript second;
        OperationId operation;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            first = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            second = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            operation = await second.ProposeAsync(idempotencyKey: key);
            await first.AppendAsync(new SessionClosed());
        }

        await using JournalReader reader = journal.OpenReader();

        Assert.Equal(operation, (await reader.FindOperationByKeyAsync(key, Ct))!.OperationId);
        Assert.Null(await reader.FindOperationByKeyAsync(Digest, Ct));
        Assert.Equal([first.SessionId, second.SessionId], (await reader.ListSessionsAsync(Ct)).Select(static row => row.SessionId));
    }

    /// <summary>Two sessions: one tainted, with one ended and one open turn; and a policy with one rule.</summary>
    private static async Task<SessionId> BuildAsync(TempJournal journal)
    {
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        SessionScript other = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        await session.AppendAsync(new TurnStarted(Turn, Digest, 6, Digest, session.Policy), new SessionTainted("web"));
        await other.AppendAsync(new TurnStarted(new TurnId(0x52), Digest, 6, Digest, other.Policy), new TurnEnded(new TurnId(0x52), TurnOutcome.EndTurn));
        await PolicyStream.AppendAsync(journal, writer, PolicyStream.Add(PolicyDocument.Default, PolicyStream.Docs));
        return session.SessionId;
    }
}
