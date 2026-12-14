using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>episode.*</c> rules of design spec P4.4 contract 5 (plan revision 35, schema 6 D5): one open episode
/// per session; it closes once, with one of four outcomes, at most 20 claims under task state's kind and
/// provenance rules and a range inside its own events; a completed episode cites a receipt that passed, with no
/// exception when task state is empty. Every refusal leaves the journal as it was.
/// </summary>
public sealed class EpisodeProjectionTests : OpenJournalTest
{
    private const string File = "file:src/a.cs@sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";

    private static readonly EpisodeClaim Found = new(TaskEntryKind.Observation, "The lexer drops a byte.", [File], Confidence.Medium);

    [Fact]
    public async Task An_episode_opens_and_closes_once_with_its_outcome_claims_and_range()
    {
        EpisodeId episode = EpisodeId.New(Journal.Ids);
        AppendReceipt opened = await Session.AppendAsync(new EpisodeOpened(episode, "Find the bug"));
        await Session.AppendAsync(new TaskAdded(TaskEntryId.New(Journal.Ids), TaskEntryKind.Decision, "Read the lexer.", []));

        AppendReceipt closed = await Session.AppendAsync(new EpisodeClosed(episode, EpisodeOutcome.Partial, [Found], opened.FirstSeq.Value, opened.FirstSeq.Value + 1));

        EpisodeRow row = Assert.Single(await EpisodesAsync());
        Assert.Equal(
            new EpisodeRow(
                episode, Session.SessionId, "Find the bug", Open: false, EpisodeOutcome.Partial,
                "[{\"confidence\":\"Medium\",\"kind\":\"Observation\",\"sources\":[\"" + File + "\"],\"statement\":\"The lexer drops a byte.\"}]",
                1, opened.FirstSeq.Value, opened.FirstSeq.Value + 1, opened.FirstSeq, closed.FirstSeq),
            row);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeClosed(episode, EpisodeOutcome.Failed, [], opened.FirstSeq.Value, opened.FirstSeq.Value));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_session_has_one_open_episode_at_most()
    {
        EpisodeId first = EpisodeId.New(Journal.Ids);
        AppendReceipt opened = await Session.AppendAsync(new EpisodeOpened(first, "One"));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeOpened(EpisodeId.New(Journal.Ids), "Two"));
        await Session.AppendAsync(new EpisodeClosed(first, EpisodeOutcome.Abandoned, [], opened.FirstSeq.Value, opened.FirstSeq.Value));
        await Session.AppendAsync(new EpisodeOpened(EpisodeId.New(Journal.Ids), "Two"));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new EpisodeOpened(first, "Again"));
    }

    [Fact]
    public async Task A_title_outside_its_limit_is_refused()
    {
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeOpened(EpisodeId.New(Journal.Ids), string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeOpened(EpisodeId.New(Journal.Ids), new string('x', 201)));

        await Session.AppendAsync(new EpisodeOpened(EpisodeId.New(Journal.Ids), new string('x', 200)));
    }

    [Fact]
    public async Task A_close_outside_the_rules_is_refused()
    {
        EpisodeId episode = EpisodeId.New(Journal.Ids);
        long first = (await Session.AppendAsync(new EpisodeOpened(episode, "Find the bug"))).FirstSeq.Value;
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.None, [], first, first));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [.. Enumerable.Repeat(Found, 21)], first, first));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [new EpisodeClaim(TaskEntryKind.Fact, "Unsourced.", [])], first, first));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [new EpisodeClaim(TaskEntryKind.Fact, "Bad.", ["file:/abs"])], first, first));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [], first - 1, first));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [], first, first - 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EpisodeClosed(episode, EpisodeOutcome.Partial, [], first, first + 1_000));
        await RejectedAsync(ErrorCodes.EntityNotFound, new EpisodeClosed(EpisodeId.New(Journal.Ids), EpisodeOutcome.Partial, [], first, first));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new EpisodeClosed(episode, EpisodeOutcome.Partial, [], first, first)));

        await Session.AppendAsync(new EpisodeClosed(episode, EpisodeOutcome.Partial, [.. Enumerable.Repeat(Found, 20)], first, first));
    }

    [Fact]
    public async Task A_completed_episode_needs_a_passed_receipt_even_with_no_task_state()
    {
        EpisodeId episode = EpisodeId.New(Journal.Ids);
        long first = (await Session.AppendAsync(new EpisodeOpened(episode, "Fix it"))).FirstSeq.Value;

        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeClosed(episode, EpisodeOutcome.Completed, [], first, first));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeClosed(episode, EpisodeOutcome.Completed, [Found], first, first));
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task The_episodes_of_a_closed_session_do_not_change()
    {
        EpisodeId episode = EpisodeId.New(Journal.Ids);
        long first = (await Session.AppendAsync(new EpisodeOpened(episode, "One"))).FirstSeq.Value;
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeClosed(episode, EpisodeOutcome.Partial, [], first, first));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EpisodeOpened(EpisodeId.New(Journal.Ids), "Two"));
    }

    private async Task<IReadOnlyList<EpisodeRow>> EpisodesAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListEpisodesAsync(Session.SessionId, Ct);
    }

    private async Task<IReadOnlyList<TaskEntryRow>> EntriesAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListTaskEntriesAsync(Session.SessionId, Ct);
    }
}
