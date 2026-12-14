using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Mcp;
using Ag1.Mcp.Client;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// Connects to a registered server (P7.4 contracts 2 and 3; plan revisions 107 to 113, design notes C6 to C12; audit
/// 2026-12-02 T3, T4, T5, T13), each check before what follows it. A stdio server: never for the network tier, which no tier has;
/// its executable hashed once for this launch, before it starts, and the launcher's pin compared after, either difference
/// disabling it; its vault variables read; started contained for the workspace and session named, to live at most a day; the
/// handshake. An HTTP server: a client through the Host's egress to its registered origin alone, and the handshake, which opens
/// its HTTP session.
/// </summary>
internal sealed class McpConnector(IContainmentLauncher launcher, ISecretVault vault, McpRegistry registry, TimeProvider time, string version, IEgressClient egress)
{
    /// <summary>The longest a live stdio server's launch may run: a day, the start's allowance within it.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMilliseconds(Domain.Containment.LaunchRequest.MaxTimeoutMs) - McpStdioServer.StartAllowance;

    /// <summary>The clock its clients run on.</summary>
    public TimeProvider Time => time;

    /// <summary>The same connector, its servers started through <paramref name="other"/>: a test's launcher on the way.</summary>
    public McpConnector WithLauncher(IContainmentLauncher other) => new(other, vault, registry, time, version, egress);

    /// <summary>The same connector on another clock, for the live servers of a test.</summary>
    public McpConnector WithTime(TimeProvider other) => new(launcher, vault, registry, other, version, egress);

    /// <summary>
    /// A connection to <paramref name="definition"/>, initialized. With <paramref name="forOwner"/>, a failed handshake carries the
    /// server's stderr, redacted: the owner reads it; a session's model never does (audit 2026-12-02 T10). A <paramref name="candidate"/>
    /// is not registered (2026-12-03): an executable that changed under it is refused, and no drift is recorded of a server there is not.
    /// </summary>
    /// <exception cref="McpException">The server is refused, drifted, or its handshake failed.</exception>
    /// <exception cref="Ag1Exception">A vault reference is not held, or the launch was refused.</exception>
    public async Task<McpConnection> ConnectAsync(McpServerDefinition definition, WorkspaceId workspaceId, SessionId sessionId, CancellationToken cancellationToken, bool forOwner = false, bool candidate = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        switch (definition)
        {
            case McpStdioDefinition stdio:
                return await StartAsync(stdio, workspaceId, sessionId, forOwner, candidate, cancellationToken).ConfigureAwait(false);

            case McpHttpDefinition http:
                // The vault's values are read at each send by the egress (plan revision 113, C12); the client never holds them.
                var transport = new McpHttpTransport(egress, http.Endpoint, http.Headers, time);
                var connection = new McpHttpConnection(new McpClient(transport, time, version, McpProtocol.HttpRevisions), transport);
                await connection.InitializeAsync(cancellationToken).ConfigureAwait(false);
                return connection;
            default:
                throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{definition.Name}' has a transport this Host does not know.");
        }
    }

    /// <summary>The checked start: never the network tier, the executable as registered, the vault's variables, the launch, the pin, the handshake.</summary>
    private async Task<McpStdioServer> StartAsync(McpStdioDefinition stdio, WorkspaceId workspaceId, SessionId sessionId, bool forOwner, bool candidate, CancellationToken cancellationToken)
    {
        // 0. No tier has the network: a server registered for it before this was refused is not started (audit T5).
        if (stdio.StartRefusal() is { } refused)
        {
            throw new McpException(ErrorCodes.McpRegistrationInvalid, $"MCP server '{stdio.Name}' is registered for T3. {refused}");
        }

        // 1. The executable as registered, before anything starts: hashed once for this launch.
        if (!File.Exists(stdio.Executable))
        {
            throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{stdio.Name}''s executable {stdio.Executable} is missing.");
        }

        Sha256Digest found = Sha256Digest.Compute(await File.ReadAllBytesAsync(stdio.Executable, cancellationToken).ConfigureAwait(false));
        if (found != stdio.ExecutableSha256)
        {
            throw candidate ? Changed(stdio) : await registry.DriftedAsync(stdio, found, cancellationToken).ConfigureAwait(false);
        }

        // 2. Its variables, read from the vault now; their values go to the launch alone, never to an event or an answer.
        Dictionary<string, string>? variables = stdio.Variables.Count + (stdio.Environment?.Count ?? 0) == 0 ? null : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> plain in stdio.Environment ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            variables![plain.Key] = plain.Value;
        }

        foreach (KeyValuePair<string, string> variable in stdio.Variables)
        {
            using SecretValue value = await vault.TryGetAsync(variable.Value, cancellationToken).ConfigureAwait(false)
                ?? throw new Ag1Exception(ErrorCodes.SecretUnavailable, $"The vault holds no secret '{variable.Value}' for MCP server '{stdio.Name}''s variable {variable.Key}, so it was not started.");
            variables![variable.Key] = value.Use(static span => new string(span));
        }

        // 3. Started contained, and the image the launcher pinned compared with the registration.
        var launch = new McpStdioLaunch(stdio.Tier, workspaceId, sessionId, stdio.Executable, stdio.Arguments, variables, Lifetime);
        McpStdioServer started = await McpStdioServer.StartAsync(launcher, launch, time, version, cancellationToken).ConfigureAwait(false);
        if (started.Receipt.ExecutableSha256 != stdio.ExecutableSha256)
        {
            Sha256Digest pinned = started.Receipt.ExecutableSha256;
            await started.DisposeAsync().ConfigureAwait(false);
            throw candidate ? Changed(stdio) : await registry.DriftedAsync(stdio, pinned, cancellationToken).ConfigureAwait(false);
        }

        // 4. The handshake: a server whose handshake failed is ended at once.
        try
        {
            _ = await started.InitializeAsync(cancellationToken).ConfigureAwait(false);
            return started;
        }
        catch (McpException failed) when (forOwner)
        {
            await started.DisposeAsync().ConfigureAwait(false);
            string stderr = started.StderrText(Redactor.Shared);
            throw stderr.Length == 0 ? failed : new McpException(failed.Code, $"{failed.Message} Its stderr ended with: {stderr}", failed);
        }
        catch
        {
            await started.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static McpException Changed(McpStdioDefinition stdio) =>
        new(ErrorCodes.McpServerDrifted, $"The executable of '{stdio.Name}' changed while it was being tested, so it was not used. Try again once it stays the same.");
}
