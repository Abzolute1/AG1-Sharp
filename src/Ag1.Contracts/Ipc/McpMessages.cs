using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

// The MCP servers' methods (design spec §7.5, P7.4 contract 3; plan revision 110, design notes C9). A registration
// names the vault's values by reference only; nothing here ever carries a value.

/// <summary>
/// <c>mcp.add</c>, and <c>mcp.register</c> before it: owner only, and asked in the approval dialog, which shows exactly what will run
/// and in which tier. Exactly one of the two transports is given.
/// </summary>
/// <param name="Stdio">A server the Host launches contained.</param>
/// <param name="Http">A server the Host reaches through its egress.</param>
public sealed record McpRegisterBody(McpStdioBody? Stdio = null, McpHttpBody? Http = null);

/// <summary>A stdio server to register.</summary>
/// <param name="Name">Its name, its key.</param>
/// <param name="Executable">The executable's absolute path.</param>
/// <param name="Arguments">The argument vector.</param>
/// <param name="Variables">Each environment variable's name and the vault reference that supplies it, or null for none.</param>
/// <param name="Tier">
/// The tier, <c>T1</c> when null, or <c>T2</c>; <c>T3</c> is refused, since no tier has the network (audit 2026-12-02 T5); <c>T4</c> runs it
/// with the user's full rights, which the approval states (2026-12-03).
/// </param>
/// <param name="Lifecycle">How long it lives unused and its calls may take; the defaults when null (audit 2026-12-02 T3).</param>
/// <param name="Environment">Variables whose values are not secret, given as they are (2026-12-03); null for none.</param>
public sealed record McpStdioBody(string Name, string Executable, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string>? Variables = null, string? Tier = null, McpLifecycleBody? Lifecycle = null, IReadOnlyDictionary<string, string>? Environment = null);

/// <summary>
/// How long a server lives unused and its calls may take (audit 2026-12-02 T3); each member left null takes its default: 600 s
/// unused, 60 s without word in a call (its progress starts it again), 300 s for any call; a tool's own limit within the maximum.
/// </summary>
/// <param name="IdleSeconds">How long a live server may stay unused, 30 to 86,400.</param>
/// <param name="CallSeconds">A call's limit without word from the server, 1 up to <paramref name="CallMaxSeconds"/>.</param>
/// <param name="CallMaxSeconds">The most any call may take, at most 3,600.</param>
/// <param name="ToolSeconds">Some tools' own limits, by name.</param>
public sealed record McpLifecycleBody(int? IdleSeconds = null, int? CallSeconds = null, int? CallMaxSeconds = null, IReadOnlyDictionary<string, int>? ToolSeconds = null);

/// <summary>An HTTP server to register.</summary>
/// <param name="Name">Its name, its key.</param>
/// <param name="Endpoint">Its https endpoint.</param>
/// <param name="Headers">The headers the vault supplies, or null for none.</param>
/// <param name="Lifecycle">How long its session lives unused and its calls may take; the defaults when null.</param>
public sealed record McpHttpBody(string Name, string Endpoint, IReadOnlyList<McpHeaderBody>? Headers = null, McpLifecycleBody? Lifecycle = null);

/// <summary>A header whose value the vault supplies.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="Secret">The vault reference of its value.</param>
/// <param name="Prefix">What comes before the value, for example <c>Bearer </c>, or null for nothing.</param>
public sealed record McpHeaderBody(string Name, string Secret, string? Prefix = null);

/// <summary><c>mcp.list</c>'s answer: every registered server.</summary>
/// <param name="Servers">The servers, by name.</param>
public sealed record McpListBody(IReadOnlyList<McpServerBody> Servers);

/// <summary>A registered server, as <c>mcp.add</c> and <c>mcp.list</c> answer it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Transport"><c>stdio</c> or <c>http</c>.</param>
/// <param name="Enabled">Whether it may be started; false once it drifted or was removed.</param>
/// <param name="IdentityDigest">Its identity digest.</param>
/// <param name="Tools">Its approved or drifted tools.</param>
/// <param name="Runs">What runs, in words: the executable and its arguments and the tier, or the endpoint; null when unreadable.</param>
/// <param name="Tier"><c>T1</c> or <c>T2</c> for a stdio server (<c>T3</c> for one registered before it was refused); null over HTTP.</param>
/// <param name="Lifecycle">Its idle time and call limits, every member given.</param>
/// <param name="LiveSessions">In how many sessions it runs now.</param>
/// <param name="Off">Whether the owner turned it off without removing it (2026-12-03): nothing starts it and its tools are not offered.</param>
/// <param name="CatalogId">The catalog entry it was added from; null for one added by hand.</param>
/// <param name="CatalogVersion">The entry's version it was added at; null for one added by hand.</param>
/// <param name="UpdateVersion">A newer version the catalog lists, which <c>mcp.catalog.update</c> adds when asked; null for none.</param>
/// <param name="Access">For a program, how it runs: <c>contained</c> or <c>full</c> (the user's full rights); null over HTTP.</param>
public sealed record McpServerBody(string Name, string Transport, bool Enabled, string IdentityDigest, IReadOnlyList<McpToolBody> Tools, string? Runs = null, string? Tier = null, McpLifecycleBody? Lifecycle = null, int LiveSessions = 0, bool Off = false, string? CatalogId = null, string? CatalogVersion = null, string? UpdateVersion = null, string? Access = null);

/// <summary><c>mcp.remove</c>: owner only. Disables the server, ends it wherever it runs, and answers the list as it then stands.</summary>
/// <param name="Server">The server's name.</param>
public sealed record McpRemoveBody(string Server);

/// <summary>
/// <c>mcp.test</c>: owner only. Starts the server apart from any session, initializes it, lists its tools, ends it, and answers how
/// each step went; a failure is answered, not raised.
/// </summary>
/// <param name="Server">The server's name; with a candidate, the candidate's name.</param>
/// <param name="WorkspaceId">The granted workspace a stdio server is started for; null for an HTTP server.</param>
/// <param name="Candidate">
/// A server being added, tested before it is saved (2026-12-03), as <c>mcp.add</c> would take it: nothing is stored, nothing is asked,
/// and nothing is recorded of its tools, which all stand <c>unapproved</c>. A candidate that names a stored key (a variable or a header
/// from the vault) is refused, since only adding it asks the owner where the key may go; a stdio candidate runs read-only (T1),
/// whatever tier it names. Checked as <c>mcp.add</c> checks it; a definition it refuses is raised, not answered.
/// </param>
public sealed record McpTestBody(string Server, WorkspaceId? WorkspaceId = null, McpRegisterBody? Candidate = null);

/// <summary>
/// Event <c>mcp.changed</c> (2026-12-03): one of the configured MCP servers changed, so a settings page reads <c>mcp.list</c> again
/// instead of asking at intervals. Not durable, and sent to every subscriber.
/// </summary>
/// <param name="Server">The server's name.</param>
/// <param name="Change">One of <see cref="McpChanges"/>.</param>
public sealed record McpChangedBody(string Server, string Change);

/// <summary>What changed of an MCP server, in <see cref="McpChangedBody"/>.</summary>
public static class McpChanges
{
    /// <summary>It was added, or added again with another definition.</summary>
    public const string Added = "added";

    /// <summary>It was removed.</summary>
    public const string Removed = "removed";

    /// <summary>It was tested, or its tools were read; how its tools stand may have changed.</summary>
    public const string Tested = "tested";

    /// <summary>One of its tools was approved.</summary>
    public const string Approved = "approved";

    /// <summary>
    /// Its state changed: it started or ended in a session, failed there, or drifted (its executable or a tool's metadata is no
    /// longer what was approved).
    /// </summary>
    public const string State = "state";
}

/// <summary><c>mcp.test</c>'s answer.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Ok">Whether it started, answered the handshake and listed its tools.</param>
/// <param name="Summary">What happened, in plain words, for a person.</param>
/// <param name="Tools">Its tools and how each stands.</param>
/// <param name="StartMilliseconds">How long the start and handshake took.</param>
/// <param name="ListMilliseconds">How long the listing took.</param>
/// <param name="Stderr">What it wrote on stderr, redacted, its last 64 KiB at most; the server's own words.</param>
/// <param name="FailedAt">The step that failed: <c>registration</c>, <c>start</c>, <c>start and handshake</c> or <c>listing its tools</c>; null when none did.</param>
/// <param name="ErrorCode">The failure's code, or null.</param>
/// <param name="Revision">The protocol revision agreed, or null.</param>
/// <param name="ServerName">The server's name for itself, untrusted, or null.</param>
/// <param name="ServerVersion">The server's version, untrusted, or null.</param>
public sealed record McpTestResultBody(string Server, bool Ok, string Summary, IReadOnlyList<McpCatalogToolBody> Tools, long StartMilliseconds, long ListMilliseconds, string Stderr, string? FailedAt = null, string? ErrorCode = null, string? Revision = null, string? ServerName = null, string? ServerVersion = null);

/// <summary><c>mcp.stderr</c>: owner only. What each live instance of a server wrote on stderr, redacted; never sent to the model.</summary>
/// <param name="Server">The server's name.</param>
public sealed record McpStderrBody(string Server);

/// <summary><c>mcp.stderr</c>'s answer: one entry per session the server runs in now.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Entries">The live instances.</param>
public sealed record McpStderrResultBody(string Server, IReadOnlyList<McpStderrEntryBody> Entries);

/// <summary>One live instance's stderr.</summary>
/// <param name="SessionId">The session it runs for.</param>
/// <param name="Text">Its last 64 KiB of stderr at most, redacted.</param>
/// <param name="Pid">Its process id.</param>
public sealed record McpStderrEntryBody(SessionId SessionId, string Text, int? Pid = null);

/// <summary>One approved or drifted tool of a server.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Permission"><c>ask</c>, <c>allow</c> or <c>deny</c>.</param>
/// <param name="Effect"><c>read</c>, <c>write</c>, <c>unknown</c> or <c>consequential</c>.</param>
/// <param name="Approved">Whether it is approved; false once it drifted.</param>
public sealed record McpToolBody(string Name, string Permission, string Effect, bool Approved);

/// <summary>
/// <c>mcp.tools</c>: owner only. Reads a server's catalog from a contained start (plan revision 111, design notes
/// C10), recording the drift of what was approved.
/// </summary>
/// <param name="Server">The server's name.</param>
/// <param name="WorkspaceId">The granted workspace a stdio server is started for; null for an HTTP server (2026-12-03).</param>
public sealed record McpToolsBody(string Server, WorkspaceId? WorkspaceId = null);

/// <summary>
/// <c>mcp.tool.approve</c>: owner only, and asked in the approval dialog over a catalog read afresh: the client that sends it answers
/// the <c>approval.requested</c> it raises, as for <c>mcp.add</c>.
/// </summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name, as the server lists it.</param>
/// <param name="WorkspaceId">The granted workspace a stdio server is started for; null for an HTTP server (2026-12-03).</param>
/// <param name="Permission"><c>ask</c> (when null), <c>allow</c> or <c>deny</c>.</param>
/// <param name="Effect"><c>unknown</c> (when null), <c>read</c>, <c>write</c> or <c>consequential</c>.</param>
public sealed record McpToolApproveBody(string Server, string Tool, WorkspaceId? WorkspaceId = null, string? Permission = null, string? Effect = null);

/// <summary><c>mcp.tools</c>'s answer: a server's catalog as it lists it now.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tools">Its tools, in its order.</param>
public sealed record McpCatalogBody(string Server, IReadOnlyList<McpCatalogToolBody> Tools);

/// <summary>One tool a server lists, and how it stands.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Description">The server's own words for it, untrusted, or null for none.</param>
/// <param name="InputSchema">Its input schema, as JSON text.</param>
/// <param name="MetadataDigest">The SHA-256 of AG1-CJ1 of its <c>{name, description, inputSchema}</c>.</param>
/// <param name="State"><c>approved</c>, <c>drifted</c>, <c>unapproved</c>, or <c>refused</c> for a name or size AG1 Sharp does not take.</param>
/// <param name="Permission">Its permission when approved, otherwise null.</param>
/// <param name="Effect">Its effect when approved, otherwise null.</param>
public sealed record McpCatalogToolBody(string Name, string? Description, string InputSchema, string MetadataDigest, string State, string? Permission = null, string? Effect = null);
