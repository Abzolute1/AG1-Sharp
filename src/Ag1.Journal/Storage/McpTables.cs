using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>mcp_servers</c> and <c>mcp_tools</c> projections (journal schema 9; plan revision 109, C8).</summary>
internal sealed class McpTables : IDisposable
{
    private const string ServerColumns = "name, transport, definition, identity_digest, state, changed_seq";
    private const string ToolColumns = "server, tool, metadata_digest, permission, effect, state, changed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _findServer;
    private readonly SqliteCommand _putServer;
    private readonly SqliteCommand _disableServer;
    private readonly SqliteCommand _removeTools;
    private readonly SqliteCommand _findTool;
    private readonly SqliteCommand _putTool;
    private readonly SqliteCommand _driftTool;
    private readonly SqliteCommand _listServers;
    private readonly SqliteCommand _listTools;

    public McpTables(JournalDatabase database)
    {
        _database = database;
        _findServer = new SqliteCommand("SELECT " + ServerColumns + " FROM mcp_servers WHERE name = $name;", database.Connection).Declare("$name");
        _putServer = new SqliteCommand(
            "INSERT INTO mcp_servers (" + ServerColumns + ") VALUES ($name, $transport, $definition, $digest, 'enabled', $seq) "
            + "ON CONFLICT (name) DO UPDATE SET transport = excluded.transport, definition = excluded.definition, "
            + "identity_digest = excluded.identity_digest, state = 'enabled', changed_seq = excluded.changed_seq;",
            database.Connection).Declare("$name", "$transport", "$definition", "$digest", "$seq");
        _disableServer = new SqliteCommand(
            "UPDATE mcp_servers SET state = 'disabled', changed_seq = $seq WHERE name = $name AND state = 'enabled';",
            database.Connection).Declare("$name", "$seq");
        _removeTools = new SqliteCommand("DELETE FROM mcp_tools WHERE server = $name;", database.Connection).Declare("$name");
        _findTool = new SqliteCommand("SELECT " + ToolColumns + " FROM mcp_tools WHERE server = $server AND tool = $tool;", database.Connection).Declare("$server", "$tool");
        _putTool = new SqliteCommand(
            "INSERT INTO mcp_tools (" + ToolColumns + ") VALUES ($server, $tool, $digest, $permission, $effect, 'approved', $seq) "
            + "ON CONFLICT (server, tool) DO UPDATE SET metadata_digest = excluded.metadata_digest, permission = excluded.permission, "
            + "effect = excluded.effect, state = 'approved', changed_seq = excluded.changed_seq;",
            database.Connection).Declare("$server", "$tool", "$digest", "$permission", "$effect", "$seq");
        _driftTool = new SqliteCommand(
            "UPDATE mcp_tools SET state = 'drifted', changed_seq = $seq WHERE server = $server AND tool = $tool AND state = 'approved';",
            database.Connection).Declare("$server", "$tool", "$seq");
        _listServers = new SqliteCommand("SELECT " + ServerColumns + " FROM mcp_servers ORDER BY name;", database.Connection);
        _listTools = new SqliteCommand("SELECT " + ToolColumns + " FROM mcp_tools ORDER BY server, tool;", database.Connection);
    }

    public McpServerRow? FindServer(string name)
    {
        using SqliteDataReader reader = _database.Use(_findServer).Bind("$name", name).ExecuteReader();
        return reader.Read() ? MapServer(reader) : null;
    }

    /// <summary>Writes the server enabled with its definition, and removes its tools' rows: an approval is bound to the definition.</summary>
    public void Register(string name, string transport, string definition, Sha256Digest digest, Seq seq)
    {
        _database.Use(_removeTools).Bind("$name", name).ExecuteNonQuery();
        _database.Use(_putServer).Bind("$name", name).Bind("$transport", transport).Bind("$definition", definition).Bind("$digest", digest).Bind("$seq", seq.Value).ExecuteNonQuery();
    }

    /// <summary>Disables an enabled server; false when it is not enabled.</summary>
    public bool TryDisable(string name, Seq seq) => _database.Use(_disableServer).Bind("$name", name).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    public McpToolRow? FindTool(string server, string tool)
    {
        using SqliteDataReader reader = _database.Use(_findTool).Bind("$server", server).Bind("$tool", tool).ExecuteReader();
        return reader.Read() ? MapTool(reader) : null;
    }

    public void Approve(string server, string tool, Sha256Digest digest, string permission, string effect, Seq seq) =>
        _database.Use(_putTool).Bind("$server", server).Bind("$tool", tool).Bind("$digest", digest).Bind("$permission", permission).Bind("$effect", effect).Bind("$seq", seq.Value).ExecuteNonQuery();

    /// <summary>Marks an approved tool drifted; false when it is not approved.</summary>
    public bool TryDrift(string server, string tool, Seq seq) =>
        _database.Use(_driftTool).Bind("$server", server).Bind("$tool", tool).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    public List<McpServerRow> ListServers()
    {
        using SqliteDataReader reader = _database.Use(_listServers).ExecuteReader();
        var rows = new List<McpServerRow>();
        while (reader.Read())
        {
            rows.Add(MapServer(reader));
        }

        return rows;
    }

    public List<McpToolRow> ListTools()
    {
        using SqliteDataReader reader = _database.Use(_listTools).ExecuteReader();
        var rows = new List<McpToolRow>();
        while (reader.Read())
        {
            rows.Add(MapTool(reader));
        }

        return rows;
    }

    public void Dispose()
    {
        _findServer.Dispose();
        _putServer.Dispose();
        _disableServer.Dispose();
        _removeTools.Dispose();
        _findTool.Dispose();
        _putTool.Dispose();
        _driftTool.Dispose();
        _listServers.Dispose();
        _listTools.Dispose();
    }

    private static McpServerRow MapServer(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetDigest(3),
        string.Equals(reader.GetString(4), "enabled", StringComparison.Ordinal),
        new Seq(reader.GetInt64(5)));

    private static McpToolRow MapTool(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetDigest(2),
        reader.GetString(3),
        reader.GetString(4),
        string.Equals(reader.GetString(5), "approved", StringComparison.Ordinal),
        new Seq(reader.GetInt64(6)));
}
