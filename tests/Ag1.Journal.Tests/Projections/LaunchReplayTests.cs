using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Projection;
using Ag1.Journal.Storage;
using Ag1.Journal.Tests.Support;
using Ag1.Testing;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The launches written before plan revision 13 (row S-P2-25) carry no volume serial, file id or size. They are
/// never appended again, only replayed, and verification replays every stored event through the same rule: such a
/// launch must replay as it is, while one appended now must carry all three.
/// </summary>
public sealed class LaunchReplayTests : IDisposable
{
    private static readonly WorkspaceId Workspace = new(0x71);

    private readonly JournalDatabase _database = JournalDatabase.OpenScratch();
    private readonly JournalTables _tables;
    private long _seq;

    public LaunchReplayTests()
    {
        _tables = new JournalTables(_database);
        Apply(WorkspaceEvents.Granted(Workspace), replaying: false);
    }

    [Fact]
    public void A_launch_written_before_revision_13_replays_without_the_executables_identity()
    {
        Apply(WorkspaceEvents.LaunchedBeforeRevision13(), replaying: true);
        Apply(WorkspaceEvents.Launched(), replaying: true);
    }

    [Fact]
    public void Appended_now_the_same_launch_is_refused_and_a_partial_identity_is_refused_even_on_replay()
    {
        JournalException appended = Assert.Throws<JournalException>(() => Apply(WorkspaceEvents.LaunchedBeforeRevision13(), replaying: false));
        JournalException partial = Assert.Throws<JournalException>(() => Apply(WorkspaceEvents.Launched() with { ExecutableSize = null }, replaying: true));

        Assert.Equal(ErrorCodes.PayloadInvalid, appended.Code);
        Assert.Equal(ErrorCodes.PayloadInvalid, partial.Code);
    }

    public void Dispose()
    {
        _tables.Dispose();
        _database.Dispose();
    }

    private void Apply(EventPayload payload, bool replaying)
    {
        var context = new EventContext(new Seq(++_seq), new Epoch(1), TestClock.Start, StreamId.ForWorkspace(Workspace), new BatchScope(), _seq, replaying);
        ProjectionRules.Apply(payload, context, _tables);
    }
}
