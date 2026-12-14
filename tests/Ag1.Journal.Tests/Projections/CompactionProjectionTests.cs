using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// Summarising compaction, rung R7 (design spec P4.4 contract 13; plan revision 35, schema 6 D13): one compaction
/// of a session is reserved at a time and the session starts no turn meanwhile; the reservation captures the version of
/// its own event and the session's policy; the activation's batch expects exactly that version, under the same policy,
/// with a summary of the session and a cut that keeps every later message and never starts with a tool result; the
/// covered messages are at R7 afterwards; a message that cannot be read refuses the activation; recovery abandons a
/// reservation an earlier writer left.
/// </summary>
public sealed class CompactionProjectionTests : GoalJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest SystemPrompt = Sha256Digest.Compute("system prompt"u8);

    [Fact]
    public async Task A_compaction_is_reserved_then_activated_and_covers_the_messages_up_to_its_cut()
    {
        TurnId turn = await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        CompactionReserved reserved = Reserved();

        await Session.AppendAsync(reserved);

        // The archive of what the summary stands for, when the activation names one, is an artifact of the session (audit 2026-12-02, X4).
        await RejectedAsync(ErrorCodes.EntityNotFound, new CompactionActivated(reserved.CompactionId, summary, 3, 4, TrajectoryRef: new ArtifactId(987_654)));
        await Session.AppendAsync(new CompactionActivated(reserved.CompactionId, summary, 3, 4, TrajectoryRef: summary));

        CompactionRow row = Assert.Single(await CompactionsAsync());
        Assert.Equal((CompactionState.Activated, summary, 3L, 4L), (row.State, row.SummaryRef, row.CutSeq, row.KeptFromSeq));
        await using (JournalReader reader = Journal.OpenReader())
        {
            IReadOnlyList<LedgerRow> ledger = await reader.ListLedgerAsync(Session.SessionId, Ct);
            Assert.Equal([1L, 2L, 3L], ledger.Where(static entry => entry.Rung == Rung.Summarised).Select(static entry => entry.MessageSeq));
            Assert.All(ledger, entry => Assert.Equal(summary, entry.ArtifactId));
        }

        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await NextTurnAsync();
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_rebase_of_a_compaction_stands_in_its_activation_batch_and_the_compile_it_was_made_for_follows_in_its_own()
    {
        // Audit 2026-12-02, V2: the activation is journaled as the rebase it is, before the request it was made for is compiled.
        TurnId turn = await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        var rebased = new ContextRebased(turn, 1, RebaseReason.CompactionActivated, 0, 9_000, 2_000);
        await RejectedAsync(ErrorCodes.PreconditionViolated, rebased);
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);

        await RejectedAsync(ErrorCodes.PreconditionViolated, rebased, new CompactionActivated(reserved.CompactionId, summary, 3, 4));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new CompactionActivated(reserved.CompactionId, summary, 3, 4), rebased with { Request = 2 });
        await Session.AppendAsync(new CompactionActivated(reserved.CompactionId, summary, 3, 4), rebased);

        Assert.Equal(CompactionState.Activated, Assert.Single(await CompactionsAsync()).State);
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_compaction_may_leave_a_users_message_it_covers_verbatim_and_nothing_else()
    {
        // Audit 2026-12-02, V7: what the user asked for in the turn the compaction runs in is not summarised.
        await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);
        var activated = new CompactionActivated(reserved.CompactionId, summary, 4, 5, PinnedSeq: 1);

        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { PinnedSeq = 2 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { PinnedSeq = 5 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { PinnedSeq = 0 });
        await Session.AppendAsync(activated);

        await using JournalReader reader = Journal.OpenReader();
        IReadOnlyList<LedgerRow> ledger = await reader.ListLedgerAsync(Session.SessionId, Ct);
        Assert.Equal([2L, 3L, 4L], ledger.Where(static entry => entry.Rung == Rung.Summarised).Select(static entry => entry.MessageSeq));
    }

    [Fact]
    public async Task A_reservation_captures_its_own_version_and_the_sessions_policy_and_is_alone()
    {
        TurnId turn = await RecordedTurnAsync();
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        CompactionReserved reserved = Reserved();
        long next = Session.Version.Value + 1;

        await RejectedAsync(ErrorCodes.PreconditionViolated, reserved with { StreamVersion = next - 1 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, reserved with { PolicyRevision = new PolicyRevision(Sha256Digest.Compute("another policy"u8)) });
        await RejectedAsync(ErrorCodes.PayloadInvalid, reserved with { ProfileId = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, reserved with { ProfileId = new string('p', 601) });
        await Session.AppendAsync(reserved);
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, reserved with { StreamVersion = next + 1 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reserved());

        // While it is reserved the session starts no turn.
        TurnId blocked = TurnId.New(Journal.Ids);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnStarted(blocked, Prompt, 6, Surface, Session.Policy), new ContextRecorded(blocked, [await MessageAsync(6, "user")]));
    }

    [Fact]
    public async Task An_activation_expects_the_captured_version_under_the_same_policy_with_a_summary_of_the_session()
    {
        await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        Ag1.Testing.Journals.SessionScript other = await Ag1.Testing.Journals.SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();
        await other.SucceedAsync(theirs, Prompt);
        ArtifactId foreign = ArtifactId.New(Journal.Ids);
        await other.AppendAsync(new ArtifactRecorded(foreign, ArtifactKind.Output, Prompt, 6, "shell", theirs, Selector: "output"));
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);
        var activated = new CompactionActivated(reserved.CompactionId, summary, 3, 4);

        await RejectedAsync(ErrorCodes.EntityNotFound, activated with { SummaryRef = foreign });
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SessionPolicyChanged(new PolicyRevision(Sha256Digest.Compute("another policy"u8))), activated);
        await RejectedAsync(ErrorCodes.EntityNotFound, activated with { CompactionId = CompactionId.New(Journal.Ids) });
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new CompactionAbandoned(reserved.CompactionId, "Not mine.")));

        // Anything else on the stream after the reservation breaks it: only abandoning it remains.
        await Session.AppendAsync(new GuardObserved("read", Prompt, Prompt));
        await RejectedAsync(ErrorCodes.PreconditionViolated, activated);
        await Session.AppendAsync(new CompactionAbandoned(reserved.CompactionId, "The stream moved on."));
        await RejectedAsync(ErrorCodes.IllegalTransition, activated);
        Assert.Equal(CompactionState.Abandoned, Assert.Single(await CompactionsAsync()).State);
    }

    [Fact]
    public async Task A_cut_keeps_every_later_message_and_never_starts_with_a_tool_result()
    {
        await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);
        var activated = new CompactionActivated(reserved.CompactionId, summary, 3, 4);

        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { CutSeq = 0, KeptFromSeq = 1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { KeptFromSeq = 5 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, activated with { CutSeq = 5, KeptFromSeq = 6 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, activated with { CutSeq = 2, KeptFromSeq = 3 });
        await Session.AppendAsync(activated with { CutSeq = 4, KeptFromSeq = 5 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_that_cannot_be_read_as_a_stored_message_refuses_the_activation(bool stored)
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        Sha256Digest odd = stored ? await BlobAsync("not a message") : Sha256Digest.Compute("never stored"u8);
        await Session.AppendAsync(new ContextRecorded(turn, [await MessageAsync(1, "user"), new RecordedMessage(2, odd, 13)]));
        ArtifactId summary = await ArtifactAsync();
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new CompactionActivated(reserved.CompactionId, summary, 1, 2));
    }

    [Fact]
    public async Task A_stored_message_whose_content_does_not_match_its_digest_refuses_the_activation()
    {
        await RecordedTurnAsync();
        ArtifactId summary = await ArtifactAsync();
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);
        string file = Journal.Paths.BlobFile((await MessageAsync(4, "assistant")).Digest);
        FileAttributes attributes = File.GetAttributes(file);
        byte[] original = await File.ReadAllBytesAsync(file, Ct);
        File.SetAttributes(file, FileAttributes.Normal);
        await File.WriteAllTextAsync(file, "{\"role\":\"assistant\",\"seq\":9}", Ct);

        await RejectedAsync(ErrorCodes.ProjectionMismatch, new CompactionActivated(reserved.CompactionId, summary, 3, 4));

        // The blob is put back as it was, so the journal this test leaves verifies.
        await File.WriteAllBytesAsync(file, original, Ct);
        File.SetAttributes(file, attributes);
    }

    [Fact]
    public async Task Recovery_abandons_a_compaction_an_earlier_writer_left_reserved()
    {
        await RecordedTurnAsync();
        CompactionReserved reserved = Reserved();
        await Session.AppendAsync(reserved);

        await ReopenAsync();
        await Session.AppendAsync(new SessionResumed());

        CompactionRow row = Assert.Single(await CompactionsAsync());
        Assert.Equal(CompactionState.Abandoned, row.State);
        await NextTurnAsync();
        await RejectedAsync(ErrorCodes.PayloadInvalid, new CompactionAbandoned(reserved.CompactionId, string.Empty));
        JournalAssert.Valid(Journal);
    }

    private CompactionReserved Reserved() =>
        new(CompactionId.New(Journal.Ids), Session.Version.Value + 1, Session.Policy, "local-qwen", SystemPrompt);

    /// <summary>An open turn whose conversation holds a question, a call, its result, an answer and a second question.</summary>
    private async Task<TurnId> RecordedTurnAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        await Session.AppendAsync(new ContextRecorded(
            turn,
            [await MessageAsync(1, "user"), await MessageAsync(2, "assistant"), await MessageAsync(3, "tool-result"), await MessageAsync(4, "assistant"), await MessageAsync(5, "user")]));
        return turn;
    }

    /// <summary>A new turn, whose prompt is the sixth message.</summary>
    private async Task NextTurnAsync()
    {
        TurnId next = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(next, Prompt, 6, Surface, Session.Policy), new ContextRecorded(next, [await MessageAsync(6, "user")]));
    }

    private async Task<RecordedMessage> MessageAsync(long seq, string role)
    {
        string json = "{\"role\":\"" + role + "\",\"seq\":" + seq.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
        Sha256Digest digest = await BlobAsync(json);
        return new RecordedMessage(seq, digest, Encoding.UTF8.GetByteCount(json));
    }

    private async Task<IReadOnlyList<CompactionRow>> CompactionsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListCompactionsAsync(Session.SessionId, Ct);
    }
}
