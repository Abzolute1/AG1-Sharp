using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Microsoft.Data.Sqlite;

namespace Ag1.Host.Tests.Durability;

/// <summary>
/// The Host keeps its owner's history in reach when the journal goes wrong (audit J1, J4): a journal that fails its
/// integrity check at start is served read-only, and <c>host.status</c> and every refused write say what is wrong and how
/// to repair it; a storage failure while it runs is answered by opening the journal again on a new epoch, which clients
/// see as the recovery's events, after which the Host writes again without a restart.
/// </summary>
public sealed class JournalHealthTests
{
    private const string Mode = "autonomous";

    [Fact]
    public async Task A_host_whose_journal_is_damaged_starts_read_only_and_says_what_is_wrong_and_how_to_repair_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string database = new JournalPaths(bench.Options.JournalDirectory).Database;

        await bench.RestartAsync(() => FlipPayloadByte(database, seq: 2));
        TestClient client = await bench.ConnectAsync();
        HostStatusBody status = await client.StatusAsync();

        Assert.Equal(HostJournalStates.ReadOnly, status.JournalState);
        Assert.Equal(ErrorCodes.JournalReadOnly.Value, status.JournalCode);
        Assert.Contains(ErrorCodes.HashChainBroken.Value, status.JournalDetail, StringComparison.Ordinal);
        Assert.Contains("ag1s-journal salvage", status.JournalDetail, StringComparison.Ordinal);
        Assert.Equal(1, status.Epoch);

        // History is read; a write is refused with the same code and the same explanation.
        Assert.Empty((await client.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions);
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => client.SetModeAsync(Mode));
        Assert.Equal(ErrorCodes.JournalReadOnly.Value, refused.Code);
        Assert.Equal(status.JournalDetail, refused.Message);
    }

    [Fact]
    public async Task A_storage_failure_while_the_host_runs_reopens_the_journal_on_a_new_epoch_and_the_host_writes_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient client = await bench.ConnectAsync();
        await client.SubscribeAsync();
        long epoch = (await client.StatusAsync()).Epoch;
        string database = new JournalPaths(bench.Options.JournalDirectory).Database;

        // Another connection holds the database's write lock past the writer's busy timeout: the storage fails under the
        // Host's request, not the request itself (design spec §7.3.2 step 5).
        HostCallException failed;
        await using (var holder = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            await holder.OpenAsync(TestContext.Current.CancellationToken);
            await using SqliteCommand begin = holder.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE;";
            await begin.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            failed = await Assert.ThrowsAsync<HostCallException>(() => client.SetModeAsync(Mode));
            begin.CommandText = "ROLLBACK;";
            await begin.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await client.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static journal => string.Equals(journal.Type, EventTypes.JournalRecoveryCompleted, StringComparison.Ordinal));
        HostStatusBody status = await client.StatusAsync();
        PolicyBody policy = await client.SetModeAsync(Mode);

        Assert.Equal(ErrorCodes.JournalStorageFailure.Value, failed.Code);
        Assert.Equal(epoch + 1, status.Epoch);
        Assert.Null(status.JournalState);
        Assert.Null(status.JournalCode);
        Assert.Null(bench.Journal.State);
        Assert.Equal(Ag1.Domain.Policy.SessionMode.Autonomous, policy.Mode);
    }

    /// <summary>Changes one bit of one stored payload of a closed journal, as a disk fault would.</summary>
    private static void FlipPayloadByte(string database, long seq)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        byte[] payload;
        using (var read = new SqliteCommand("SELECT payload FROM events WHERE seq = $seq;", connection))
        {
            read.Parameters.AddWithValue("$seq", seq);
            payload = (byte[])read.ExecuteScalar()!;
        }

        payload[0] ^= 0x01;
        using var write = new SqliteCommand("UPDATE events SET payload = $payload WHERE seq = $seq;", connection);
        write.Parameters.AddWithValue("$payload", payload);
        write.Parameters.AddWithValue("$seq", seq);
        Assert.Equal(1, write.ExecuteNonQuery());
    }
}
