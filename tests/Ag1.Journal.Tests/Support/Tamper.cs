using System.Globalization;
using Ag1.Domain.Journaling;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Testing.Journals;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>
/// Damages a closed journal directly through SQLite, the way a disk fault or an attacker with file access would,
/// so the tests can prove that verification notices.
/// </summary>
internal sealed class Tamper : IDisposable
{
    private readonly SqliteConnection _connection;

    public Tamper(TempJournal journal)
    {
        journal.MarkDamaged();
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString());
        _connection.Open();
    }

    /// <summary>The event columns whose bytes the hash chain protects.</summary>
    public enum Column
    {
        Payload = 0,
        Hash,
        PrevHash,
    }

    /// <summary>Flips one bit of one byte of a blob column of one event. Calling it again restores the row.</summary>
    public void FlipByte(long seq, Column column, int index)
    {
        byte[] bytes = Read(seq, column);
        bytes[index % bytes.Length] ^= 0x01;
        Write(seq, column, bytes);
    }

    public int Length(long seq, Column column) => Read(seq, column).Length;

    public void DeleteEvent(long seq)
    {
        using var command = new SqliteCommand("DELETE FROM events WHERE seq = $seq;", _connection);
        command.Parameters.AddWithValue("$seq", seq);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetOperationState(string operationId, string state)
    {
        using var command = new SqliteCommand("UPDATE operations SET state = $state WHERE op_id = $id;", _connection);
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$id", operationId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetSessionMutationSeq(string sessionId, long value)
    {
        using var command = new SqliteCommand("UPDATE sessions SET workspace_mutation_seq = $value WHERE session_id = $id;", _connection);
        command.Parameters.AddWithValue("$value", value);
        command.Parameters.AddWithValue("$id", sessionId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void ClearTicketConsumption(string ticketId)
    {
        using var command = new SqliteCommand("UPDATE tickets SET consumed_seq = NULL WHERE ticket_id = $id;", _connection);
        command.Parameters.AddWithValue("$id", ticketId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetTurnRequests(string turnId, int value)
    {
        using var command = new SqliteCommand("UPDATE turns SET requests = $value WHERE turn_id = $id;", _connection);
        command.Parameters.AddWithValue("$value", value);
        command.Parameters.AddWithValue("$id", turnId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetSessionTainted(string sessionId, bool tainted)
    {
        using var command = new SqliteCommand("UPDATE sessions SET tainted = $value WHERE session_id = $id;", _connection);
        command.Parameters.AddWithValue("$value", tainted ? 1 : 0);
        command.Parameters.AddWithValue("$id", sessionId);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Sets every MCP tool's permission (journal schema 9).</summary>
    public void SetMcpToolPermission(string permission) => SchemaNineSql.SetToolPermission(_connection, permission);

    /// <summary>Sets every MCP server's state (journal schema 9).</summary>
    public void SetMcpServerState(string state) => SchemaNineSql.SetServerState(_connection, state);

    public void SetPolicyMode(string mode)
    {
        using var command = new SqliteCommand("UPDATE policy SET mode = $mode WHERE id = 1;", _connection);
        command.Parameters.AddWithValue("$mode", mode);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Renames the one stored policy rule.</summary>
    public void SetPolicyRuleKey(string key)
    {
        using var command = new SqliteCommand("UPDATE policy_rules SET rule_key = $key;", _connection);
        command.Parameters.AddWithValue("$key", key);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetMetaHeadSeq(long value)
    {
        using var command = new SqliteCommand("UPDATE meta SET value = $value WHERE key = 'head_seq';", _connection);
        command.Parameters.AddWithValue("$value", value.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public void SetUserVersion99()
    {
        using var command = new SqliteCommand("PRAGMA user_version = 99;", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 1 build wrote: no grant tables, version 1.</summary>
    public void DowngradeToVersionOne()
    {
        DowngradeToVersionTwo();
        using var command = new SqliteCommand(
            "DROP TABLE workspace_grants; DROP TABLE toolchain_grants; PRAGMA user_version = 1; UPDATE meta SET value = '1' WHERE key = 'schema_version';",
            _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 2 build wrote: no turn or policy tables, no taint flag, version 2.</summary>
    public void DowngradeToVersionTwo()
    {
        DowngradeToVersionThree();
        using var command = new SqliteCommand(
            "DROP TABLE turns; DROP TABLE policy; DROP TABLE policy_rules; ALTER TABLE sessions DROP COLUMN tainted; PRAGMA user_version = 2; UPDATE meta SET value = '2' WHERE key = 'schema_version';",
            _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Makes the file exactly what a schema version 3 build wrote: no artifacts, no context ledger, no context
    /// key, none of the two egress tables, version 3.
    /// </summary>
    public void DowngradeToVersionThree()
    {
        DowngradeToVersionFour();
        using var command = new SqliteCommand(
            "DROP TABLE policy_egress; DROP TABLE egress_requests; "
            + "DROP TABLE context_ledger; DROP INDEX artifacts_by_session; DROP INDEX artifacts_by_operation; DROP TABLE artifacts; "
            + "ALTER TABLE sessions DROP COLUMN context_key; ALTER TABLE sessions DROP COLUMN ledger_seq; ALTER TABLE sessions DROP COLUMN context_messages; "
            + "PRAGMA user_version = 3; UPDATE meta SET value = '3' WHERE key = 'schema_version';",
            _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Makes the file exactly what a schema version 5 build wrote: none of the tables or columns of version 6, and
    /// the <c>approvals</c> table of version 5 with every row whose subject version 5 knows, version 5.
    /// </summary>
    public void DowngradeToVersionFive()
    {
        DowngradeToVersionSeven();
        OlderSchemaSql.DowngradeToVersionFive(_connection);
    }

    /// <summary>
    /// Makes the file exactly what a schema version 4 build wrote: the <c>approvals</c> table of version 1, with
    /// every operation's approval in it and no subject or stream, no session mode, version 4.
    /// </summary>
    public void DowngradeToVersionFour()
    {
        DowngradeToVersionFive();
        using var command = new SqliteCommand(
            """
            CREATE TABLE approvals_v4 (
                approval_id TEXT PRIMARY KEY,
                op_id TEXT NOT NULL REFERENCES operations (op_id),
                state TEXT NOT NULL,
                action_digest BLOB NOT NULL CHECK (length(action_digest) = 32),
                workspace_mutation_seq INTEGER NOT NULL,
                policy_revision BLOB NOT NULL CHECK (length(policy_revision) = 32),
                requested_utc TEXT NOT NULL,
                request_expires_utc TEXT NOT NULL,
                granted_utc TEXT,
                grant_expires_utc TEXT,
                epoch INTEGER NOT NULL,
                last_seq INTEGER NOT NULL
            ) WITHOUT ROWID;
            INSERT INTO approvals_v4
                SELECT approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc,
                    request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq
                FROM approvals WHERE subject = 'operation';
            DROP TABLE approvals;
            ALTER TABLE approvals_v4 RENAME TO approvals;
            CREATE INDEX approvals_by_operation ON approvals (op_id);
            ALTER TABLE sessions DROP COLUMN mode;
            PRAGMA user_version = 4;
            UPDATE meta SET value = '4' WHERE key = 'schema_version';
            """,
            _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 8 build wrote (plan revision 109, mcp-P7.md C8), version 8.</summary>
    public void DowngradeToVersionEight()
    {
        DropSchemaFourteen();
        DropSchemaTwelve();
        DropSchemaEleven();
        SchemaNineSql.DowngradeToVersionEight(_connection);
    }

    /// <summary>Makes the file exactly what a schema version 9 build wrote (plan revision 124, H3).</summary>
    public void DowngradeToVersionNine()
    {
        DropSchemaFourteen();
        DropSchemaTwelve();
        DropSchemaEleven();
        SchemaNineSql.DowngradeToVersionNine(_connection);
    }

    /// <summary>Makes the file exactly what a schema version 10 build wrote: no <c>usage_days</c> (the cost meter of 2026-12-03), version 10.</summary>
    public void DowngradeToVersionTen()
    {
        DropSchemaFourteen();
        DropSchemaTwelve();
        DropSchemaEleven();
        using var command = new SqliteCommand("PRAGMA user_version = 10; UPDATE meta SET value = '10' WHERE key = 'schema_version';", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Whether the file has a table named <paramref name="table"/>.</summary>
    public bool HasTable(string table) => TableSql(table).Length > 0;

    /// <summary>Makes the file exactly what a schema version 11 build wrote: no <c>access</c> column on a session (the access levels of 2026-12-03), version 11.</summary>
    public void DowngradeToVersionEleven()
    {
        DropSchemaFourteen();
        DropSchemaTwelve();
        using var command = new SqliteCommand("PRAGMA user_version = 11; UPDATE meta SET value = '11' WHERE key = 'schema_version';", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Makes the file exactly what a schema version 12 build wrote: version 13 (the owner, 2026-12-05, row D-P8-115) changed no table,
    /// so only the stamp differs.
    /// </summary>
    public void DowngradeToVersionTwelve()
    {
        DropSchemaFourteen();
        using var command = new SqliteCommand("PRAGMA user_version = 12; UPDATE meta SET value = '12' WHERE key = 'schema_version';", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Makes the file exactly what a schema version 13 build wrote: no <c>limit_turns_none</c> on a subagent (row D-P8-124), version 13.
    /// </summary>
    public void DowngradeToVersionThirteen()
    {
        DropSchemaFourteen();
        using var command = new SqliteCommand("PRAGMA user_version = 13; UPDATE meta SET value = '13' WHERE key = 'schema_version';", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 14 build wrote: receipts of a build or a test only (2026-12-10), version 14.</summary>
    public void DowngradeToVersionFourteen() => SchemaSixteenSql.DowngradeToVersionFourteen(_connection);

    /// <summary>Makes the file exactly what a schema version 15 build wrote: no plan rules or revisions, version 15.</summary>
    public void DowngradeToVersionFifteen() => SchemaSixteenSql.DowngradeToVersionFifteen(_connection);

    private void DropSchemaFourteen()
    {
        // Every version before 15 also has the receipts table of version 14, and none has the plan tables of 16.
        SchemaSixteenSql.Drop(_connection);
        SchemaFifteenSql.DropStrength(_connection);
        using var command = new SqliteCommand("ALTER TABLE subagents DROP COLUMN limit_turns_none;", _connection);
        command.ExecuteNonQuery();
    }

    private void DropSchemaTwelve()
    {
        using var command = new SqliteCommand("ALTER TABLE sessions DROP COLUMN access;", _connection);
        command.ExecuteNonQuery();
    }

    private void DropSchemaEleven()
    {
        using var command = new SqliteCommand("DROP INDEX usage_days_by_root; DROP INDEX usage_days_by_session; DROP TABLE usage_days;", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>The <c>CREATE</c> statement of <paramref name="table"/>, as SQLite keeps it.</summary>
    public string TableSql(string table)
    {
        using var command = new SqliteCommand("SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $name;", _connection);
        command.Parameters.AddWithValue("$name", table);
        return command.ExecuteScalar() as string ?? string.Empty;
    }

    /// <summary>Makes the file exactly what a schema version 7 build wrote: no vault table, no Hello column and the approvals of version 6 (plan revisions 90 and 91, C35), version 7.</summary>
    public void DowngradeToVersionSeven()
    {
        DowngradeToVersionEight();
        OlderSchemaSql.DowngradeToVersionSeven(_connection);
    }

    /// <summary>Makes the file exactly what a schema version 6 build wrote: no receipt results (plan revision 60, B5), version 6.</summary>
    public void DowngradeToVersionSix()
    {
        DowngradeToVersionSeven();
        using var command = new SqliteCommand(
            "ALTER TABLE verification_receipts DROP COLUMN results; PRAGMA user_version = 6; UPDATE meta SET value = '6' WHERE key = 'schema_version';",
            _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Whether <paramref name="table"/> has the column <paramref name="column"/>; reads only.</summary>
    public bool HasColumn(string table, string column)
    {
        using var command = new SqliteCommand("SELECT count(*) FROM pragma_table_info($table) WHERE name = $column;", _connection);
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        return (long)command.ExecuteScalar()! == 1;
    }

    /// <summary>How many rows the fourteen tables of schema version 6 hold together; reads only.</summary>
    public long RowsInSchemaSixTables()
    {
        using var command = new SqliteCommand(
            """
            SELECT (SELECT count(*) FROM goals)
                + (SELECT count(*) FROM plans)
                + (SELECT count(*) FROM task_entries)
                + (SELECT count(*) FROM todo_items)
                + (SELECT count(*) FROM memory_docs)
                + (SELECT count(*) FROM episodes)
                + (SELECT count(*) FROM leases)
                + (SELECT count(*) FROM subagents)
                + (SELECT count(*) FROM subagent_checkpoints)
                + (SELECT count(*) FROM jobs)
                + (SELECT count(*) FROM verification_receipts)
                + (SELECT count(*) FROM budget_entries)
                + (SELECT count(*) FROM compactions)
                + (SELECT count(*) FROM guard_observations)
            """,
            _connection);
        return (long)command.ExecuteScalar()!;
    }

    public void SetForeignApplicationId()
    {
        using var command = new SqliteCommand("PRAGMA application_id = 7;", _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Rewrites the type and schema version of the last event and repairs its hash and the recorded head, so that
    /// the chain itself is intact and only the registry can object.
    /// </summary>
    public void RewriteLastEvent(JournalEvent last, string type, int schemaVersion)
    {
        Sha256Digest hash = EventChain.ComputeHash(
            last.PrevHash,
            new ChainedEvent(last.Seq, last.Epoch, last.Stream, last.StreamSeq, type, schemaVersion, UtcTimestamp.ToText(last.OccurredUtc), last.PayloadSha256));
        using (var update = new SqliteCommand("UPDATE events SET type = $type, schema_ver = $version, hash = $hash WHERE seq = $seq;", _connection))
        {
            update.Parameters.AddWithValue("$type", type);
            update.Parameters.AddWithValue("$version", schemaVersion);
            update.Parameters.AddWithValue("$hash", hash.ToArray());
            update.Parameters.AddWithValue("$seq", last.Seq.Value);
            Assert.Equal(1, update.ExecuteNonQuery());
        }

        using var head = new SqliteCommand("UPDATE meta SET value = $value WHERE key = 'head_hash';", _connection);
        head.Parameters.AddWithValue("$value", hash.ToString());
        Assert.Equal(1, head.ExecuteNonQuery());
    }

    public void Dispose() => _connection.Dispose();

    private byte[] Read(long seq, Column column)
    {
        using SqliteCommand command = column switch
        {
            Column.Payload => new SqliteCommand("SELECT payload FROM events WHERE seq = $seq;", _connection),
            Column.Hash => new SqliteCommand("SELECT hash FROM events WHERE seq = $seq;", _connection),
            _ => new SqliteCommand("SELECT prev_hash FROM events WHERE seq = $seq;", _connection),
        };
        command.Parameters.AddWithValue("$seq", seq);
        return (byte[])command.ExecuteScalar()!;
    }

    private void Write(long seq, Column column, byte[] bytes)
    {
        using SqliteCommand command = column switch
        {
            Column.Payload => new SqliteCommand("UPDATE events SET payload = $bytes WHERE seq = $seq;", _connection),
            Column.Hash => new SqliteCommand("UPDATE events SET hash = $bytes WHERE seq = $seq;", _connection),
            _ => new SqliteCommand("UPDATE events SET prev_hash = $bytes WHERE seq = $seq;", _connection),
        };
        command.Parameters.AddWithValue("$bytes", bytes);
        command.Parameters.AddWithValue("$seq", seq);
        Assert.Equal(1, command.ExecuteNonQuery());
    }
}
