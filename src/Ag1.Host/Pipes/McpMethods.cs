using System.Text.RegularExpressions;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Mcp;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Control;
using Ag1.Host.Mcp;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Pipes;

/// <summary>
/// <c>mcp.add</c> (and <c>mcp.register</c>), <c>mcp.list</c>, <c>mcp.remove</c>, <c>mcp.test</c> and <c>mcp.stderr</c> (design spec
/// §7.5, P7.4 contract 3; plan revision 110, design notes C9; audit 2026-12-02, item 7). A registration is checked
/// in full before anything is asked (<c>AG1-MCP-015</c>): a stdio server never for the network tier, which no tier has; its
/// executable read through its final path for its SHA-256; then the owner is asked (<see cref="McpRequests"/>). A server added
/// again, or removed, is ended wherever it runs.
/// </summary>
internal sealed partial class McpMethods(McpRequests requests, JournalReader reader, McpCatalog catalog, Ag1.Host.Mcp.Catalog.CatalogPending pending)
{
    private const int MaxVariables = 32;

    /// <summary>Registers the server the body describes, once the owner approves, and answers it as listed.</summary>
    public async Task<McpServerBody> RegisterAsync(ClientConnection from, McpRegisterBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        McpServerDefinition definition = (body.Stdio, body.Http) switch
        {
            ({ } stdio, null) => await StdioAsync(stdio, cancellationToken).ConfigureAwait(false),
            (null, { } http) => Http(http),
            _ => throw Invalid("A registration gives exactly one of stdio and http."),
        };
        await requests.RegisterAsync(from, definition, cancellationToken).ConfigureAwait(false);
        pending.ManualRegistrationSaved(definition);

        // What ran under the definition before was approved as something else (audit 2026-12-02 T3).
        await catalog.Live.EndServerAsync(definition.Name).ConfigureAwait(false);
        catalog.Registry.Notify(definition.Name, McpChanges.Added);
        return (await ListAsync(cancellationToken).ConfigureAwait(false)).Servers.Single(server => string.Equals(server.Name, definition.Name, StringComparison.Ordinal));
    }

    /// <summary>Removes the server, ends it wherever it runs, and answers the list as it then stands.</summary>
    public async Task<McpListBody> RemoveAsync(McpRemoveBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await requests.RemoveAsync(body.Server, cancellationToken).ConfigureAwait(false);
        await catalog.Live.EndServerAsync(body.Server).ConfigureAwait(false);
        catalog.Removed?.Invoke(body.Server);
        catalog.Registry.Notify(body.Server, McpChanges.Removed);
        return await ListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the server, or a candidate being added (2026-12-03), apart from any session and answers how each step went, in words. A
    /// candidate is checked as an addition is, stores nothing, names no stored key, and runs read-only.
    /// </summary>
    public async Task<McpTestResultBody> TestAsync(McpTestBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Candidate is { } candidate)
        {
            McpServerDefinition definition = await CandidateAsync(body.Server, candidate, cancellationToken).ConfigureAwait(false);
            return McpTestWords.Body(await catalog.TestCandidateAsync(definition, body.WorkspaceId, cancellationToken).ConfigureAwait(false));
        }

        McpTestReport report = await catalog.TestAsync(body.Server, body.WorkspaceId, cancellationToken).ConfigureAwait(false);
        catalog.Registry.Notify(body.Server, McpChanges.Tested);
        return McpTestWords.Body(report);
    }

    /// <summary>A candidate's definition, checked as an addition is, then held to what a test before saving may do.</summary>
    private static async Task<McpServerDefinition> CandidateAsync(string server, McpRegisterBody candidate, CancellationToken cancellationToken)
    {
        McpServerDefinition definition = (candidate.Stdio, candidate.Http) switch
        {
            ({ } stdio, null) => await StdioAsync(stdio, cancellationToken).ConfigureAwait(false),
            (null, { } http) => Http(http),
            _ => throw Invalid("A server to test gives exactly one of stdio and http."),
        };
        if (!string.Equals(definition.Name, server, StringComparison.Ordinal))
        {
            throw Invalid("A server tested before it is added is named by its own name.");
        }

        return definition switch
        {
            McpStdioDefinition { Variables.Count: > 0 } or McpHttpDefinition { Headers.Count: > 0 } =>
                throw Invalid("A server that uses a stored key is tested once it is added: adding it asks you where the key may go. Add it, then test it."),
            McpStdioDefinition stdio => stdio with { Tier = ContainmentTier.ReadOnly },
            _ => definition,
        };
    }

    /// <summary>What the server's live instances wrote on stderr, redacted.</summary>
    public McpStderrResultBody Stderr(McpStderrBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return new McpStderrResultBody(body.Server, [.. catalog.Live.Stderr(body.Server, Redactor.Shared).Select(static entry => new McpStderrEntryBody(entry.Session, entry.Text, entry.Pid))]);
    }

    /// <summary>Every registered server, with its approved or drifted tools.</summary>
    public async Task<McpListBody> ListAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<McpServerRow> servers = await reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<McpToolRow> tools = await reader.ListMcpToolsAsync(cancellationToken).ConfigureAwait(false);
        return new McpListBody([.. servers.Select(server => Listed(server, tools))]);
    }

    /// <summary>
    /// Reads <paramref name="body"/>'s server's catalog from a contained start, recording the drift of what was approved, and
    /// answers how each tool stands (plan revision 111, design notes C10). It asks nothing.
    /// </summary>
    public async Task<McpCatalogBody> ToolsAsync(McpToolsBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        McpCatalogRead read = await catalog.ReadAsync(body.Server, body.WorkspaceId, cancellationToken).ConfigureAwait(false);
        catalog.Registry.Notify(body.Server, McpChanges.Tested);
        return new McpCatalogBody(read.Definition.Name, [.. read.Tools.Select(static tool => new McpCatalogToolBody(
            tool.Definition.Name,
            tool.Definition.Description,
            tool.Definition.InputSchema.GetRawText(),
            tool.MetadataDigest.ToString(),
            McpTestWords.StateName(tool.State),
            tool.Approval?.Permission,
            tool.Approval?.Effect))]);
    }

    /// <summary>
    /// Approves one tool's permission and effect over a catalog read afresh, once the owner approves the question, and answers
    /// the catalog as it then stands (plan revision 111, C10). The trust words are checked before the server is started.
    /// </summary>
    public async Task<McpCatalogBody> ApproveToolAsync(ClientConnection from, McpToolApproveBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string permission = body.Permission ?? McpTrustWords.Ask;
        string effect = body.Effect ?? McpTrustWords.Unknown;
        if (!McpTrustWords.IsPermission(permission) || !McpTrustWords.IsEffect(effect))
        {
            throw new McpException(ErrorCodes.McpTrustInvalid, "A tool's permission is ask, allow or deny, and its effect read, write, unknown or consequential.");
        }

        McpCatalogRead read = await catalog.ReadAsync(body.Server, body.WorkspaceId, cancellationToken).ConfigureAwait(false);
        McpListedTool tool = read.Tools.FirstOrDefault(listed => string.Equals(listed.Definition.Name, body.Tool, StringComparison.Ordinal))
            ?? throw new McpException(ErrorCodes.McpToolUnlisted, $"MCP server '{body.Server}' does not list a tool named '{body.Tool}' now.");
        if (McpRegistry.RefusalOf(tool.Definition) is { } refused)
        {
            throw new McpException(ErrorCodes.McpTrustInvalid, $"Tool '{body.Tool}' of MCP server '{body.Server}' cannot be approved: {refused}.");
        }
        await requests.ApproveToolAsync(from, read, tool, permission, effect, cancellationToken).ConfigureAwait(false);
        catalog.Registry.Notify(body.Server, McpChanges.Approved);
        return await ToolsAsync(new McpToolsBody(body.Server, body.WorkspaceId), cancellationToken).ConfigureAwait(false);
    }

    private McpServerBody Listed(McpServerRow server, IReadOnlyList<McpToolRow> tools)
    {
        McpServerDefinition? definition = null;
        try
        {
            definition = McpRegistry.DefinitionOf(server);
        }
        catch (McpException)
        {
            // A definition that cannot be read is listed by its name and digest alone.
        }

        int live = catalog.Live.Sessions.Values.Count(session => session.Servers.GetValueOrDefault(server.Name) is { IsLive: true });
        var body = new McpServerBody(
            server.Name,
            server.Transport,
            server.Enabled,
            server.IdentityDigest.ToString(),
            [.. tools.Where(tool => string.Equals(tool.Server, server.Name, StringComparison.Ordinal)).Select(static tool => new McpToolBody(tool.Tool, tool.Permission, tool.Effect, tool.Approved))],
            definition is null ? null : McpWords.Runs(definition),
            definition is null ? null : McpWords.TierName(definition),
            definition is null ? null : McpWords.Body(definition.Life),
            live);
        return catalog.Describe is null ? body : catalog.Describe(body);
    }

    private static async Task<McpStdioDefinition> StdioAsync(McpStdioBody stdio, CancellationToken cancellationToken)
    {
        Name(stdio.Name);
        if (!Path.IsPathFullyQualified(stdio.Executable) || !File.Exists(stdio.Executable))
        {
            throw Invalid("A stdio server's executable is an absolute path to an existing file.");
        }

        string final = new FileInfo(stdio.Executable).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Path.GetFullPath(stdio.Executable);
        if (stdio.Arguments.Any(static argument => argument.Contains('\0', StringComparison.Ordinal)))
        {
            throw Invalid("A stdio server's argument may hold no NUL.");
        }

        IReadOnlyDictionary<string, string> variables = stdio.Variables ?? new Dictionary<string, string>(StringComparer.Ordinal);
        if (variables.Count > MaxVariables || variables.Any(static variable => !VariableName().IsMatch(variable.Key) || variable.Key.StartsWith("AG1S_", StringComparison.OrdinalIgnoreCase) || !IsReference(variable.Value)))
        {
            throw Invalid("A stdio server has at most 32 variables, each named by a letter or underscore and up to 63 more letters, digits or underscores, not AG1S_, from a vault reference: a secret's name, lower-case letters, digits, '.', '-' or '_'.");
        }

        IReadOnlyDictionary<string, string> plain = stdio.Environment ?? new Dictionary<string, string>(StringComparer.Ordinal);
        if (variables.Count + plain.Count > MaxVariables || plain.Any(variable => !VariableName().IsMatch(variable.Key) || variable.Key.StartsWith("AG1S_", StringComparison.OrdinalIgnoreCase)
            || variables.ContainsKey(variable.Key) || variable.Value.Length > 8_192 || variable.Value.Contains('\0', StringComparison.Ordinal)))
        {
            throw Invalid("A stdio server has at most 32 variables in all; a plain one is named as a vault one is, not twice, and its value is at most 8,192 characters without NUL.");
        }

        // T3 gives a stdio server nothing T2 does not: no sandbox tier has the network (audit T5). T4 runs it as the user, which the
        // owner chose, and the question says so (2026-12-03).
        ContainmentTier tier = stdio.Tier switch
        {
            null or "T1" => ContainmentTier.ReadOnly,
            "T2" => ContainmentTier.Write,
            "T3" => throw Invalid(McpStdioDefinition.NetworkRefusal),
            "T4" => ContainmentTier.HostControl,
            _ => throw Invalid("A stdio server runs in tier T1 or T2, or T4 with your full rights."),
        };
        McpLifecycle? lifecycle = Lifecycle(stdio.Lifecycle);
        Sha256Digest digest = Sha256Digest.Compute(await File.ReadAllBytesAsync(final, cancellationToken).ConfigureAwait(false));
        return new McpStdioDefinition(stdio.Name, final, digest, [.. stdio.Arguments], new Dictionary<string, string>(variables, StringComparer.Ordinal), tier, lifecycle, plain.Count == 0 ? null : new Dictionary<string, string>(plain, StringComparer.Ordinal));
    }

    private static McpHttpDefinition Http(McpHttpBody http)
    {
        Name(http.Name);
        if (!Uri.TryCreate(http.Endpoint, UriKind.Absolute, out Uri? endpoint) || McpHttpTransport.EndpointRefusal(endpoint) is not null)
        {
            throw Invalid("An HTTP server's endpoint is an https URL with no user information and no fragment.");
        }

        IReadOnlyList<McpHeaderBody> headers = http.Headers ?? [];
        if (headers.Any(static header => !HeaderName().IsMatch(header.Name) || !IsReference(header.Secret) || (header.Prefix?.Any(char.IsControl) ?? false)))
        {
            throw Invalid("An HTTP server's header has a token name, a vault reference (a secret's name, lower-case letters, digits, '.', '-' or '_') and a prefix without control characters.");
        }

        return new McpHttpDefinition(http.Name, endpoint, [.. headers.Select(static header => new SecretHeader(header.Name, header.Secret, header.Prefix ?? string.Empty))], Lifecycle(http.Lifecycle));
    }

    /// <summary>The lifecycle asked for, checked; null for the defaults, so that they write as nothing.</summary>
    private static McpLifecycle? Lifecycle(McpLifecycleBody? body)
    {
        McpLifecycle? life = McpWords.Lifecycle(body);
        return life is null ? null
            : life.Refusal() is { } refusal ? throw Invalid(refusal)
            : life.IsDefault ? null
            : life;
    }

    private static void Name(string name)
    {
        if (!McpNames.IsServerName(name))
        {
            throw Invalid("An MCP server's name is a lower-case letter, then up to 31 lower-case letters, digits, underscores or hyphens.");
        }
    }

    // A reference names a value the vault can give: the name of one of its provider-kind secrets (plan revision 113, C12). Any
    // other text could be registered and approved, and never resolve.
    private static bool IsReference(string? reference) => SecretNames.Refusal(SecretNames.ProviderKind, reference) is null;

    private static McpException Invalid(string why) => new(ErrorCodes.McpRegistrationInvalid, why);

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VariableName();

    [GeneratedRegex(@"\A[!#$%&'*+.^_`|~0-9A-Za-z-]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderName();
}
