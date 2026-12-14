using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

public sealed class StatisticsTests : OpenJournalTest
{
    [Fact]
    public async Task Statistics_count_every_table_in_one_snapshot()
    {
        OperationId succeeded = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(succeeded);
        await Session.StartNewOperationAsync();
        OperationId awaiting = await Session.ProposeAsync();
        await Session.AskAsync(awaiting);
        await Session.AppendAsync(new OpDenied(await Session.ProposeAsync(), "policy"));
        using (var content = new MemoryStream([1, 2, 3, 4, 5]))
        {
            await Writer.Blobs.PutAsync(content, Ct);
        }

        await using JournalReader reader = Journal.OpenReader();
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);

        Assert.Equal((await reader.GetHeadAsync(Ct)).Seq, statistics.HeadSeq);
        Assert.Equal(new Epoch(1), statistics.Epoch);
        Assert.Equal(statistics.HeadSeq.Value, statistics.Events);
        Assert.Equal(await reader.CountEventsAsync(Ct), statistics.Events);
        Assert.Equal(1, statistics.Epochs);
        Assert.Equal(1, statistics.Sessions);
        Assert.Equal(4, statistics.Operations);
        Assert.Equal(1, statistics.Approvals);
        Assert.Equal(2, statistics.Tickets);
        Assert.Equal(1, statistics.Blobs);
        Assert.Equal(5, statistics.BlobBytes);
        Assert.Equal(
            new SortedDictionary<string, long>(StringComparer.Ordinal) { ["AwaitingApproval"] = 1, ["Denied"] = 1, ["Started"] = 1, ["Succeeded"] = 1 },
            statistics.OperationsByState);
    }

    [Fact]
    public async Task A_new_journal_has_only_its_two_journal_events()
    {
        await using JournalReader reader = Journal.OpenReader();

        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);

        Assert.Equal(3, statistics.Events);
        Assert.Equal(0, statistics.Operations);
        Assert.Equal(0, statistics.Blobs);
        Assert.Empty(statistics.OperationsByState);
        Assert.Equal(statistics, statistics with { });
    }
}
