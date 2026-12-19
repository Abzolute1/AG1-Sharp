using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Pipes;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// <c>mcp.catalog.list</c>, <c>.show</c>, <c>.refresh</c>, <c>.icon</c>, <c>.add</c>, <c>.update</c> and <c>mcp.switch</c> (the owner's
/// request of 2026-12-03): the catalog searched and reviewed; read again from the registry when the owner asks or opens the directory on a
/// copy a day old (D-P8-55), with how far a reading has come; each shown row's logo (D-P8-56); an entry added through <c>mcp.add</c>'s own
/// path and tested at once; a configured server turned off and on, and updated to the catalog's newer version only when asked.
/// </summary>
internal sealed class CatalogMethods(CatalogStore store, CatalogRefresher refresher, CatalogLinks links, CatalogAdder adder, McpMethods mcp, McpCatalog catalog, Func<CancellationToken, Task<PackageFacts>> facts, CatalogIcons? icons = null, TimeProvider? time = null)
{
    /// <summary>How many servers a reading reads between two reports of how far it has come.</summary>
    public const int ProgressStep = 2_000;

    private int _progress;

    /// <summary>Told the catalog's source whenever a reading starts, comes on, ends or fails; the Host sends it as <c>mcp.catalog.changed</c>.</summary>
    public Action<McpCatalogSourceBody>? Changed { get; init; }

    /// <summary>
    /// A sentence the review adds to an entry's description; null for none. The Host sets it once GitHub is wired: GitHub's own MCP server,
    /// reviewed while GitHub is connected, is said to be a second way into the same repositories (GitHub stage 2).
    /// </summary>
    public Func<string, string?>? Note { get; set; }

    /// <summary>Where the entries come from now, with whether a reading runs and how far it has come.</summary>
    public McpCatalogSourceBody Source => refresher.IsRunning
        ? store.Source with { Updating = true, Progress = Volatile.Read(ref _progress) }
        : store.Source;

    /// <summary>Answers one method of the family; <paramref name="home"/> is the folder a local server is tested in, when none is named.</summary>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, string method, JsonElement? body, Func<CancellationToken, Task<WorkspaceId>> home, Func<string, CancellationToken, Task> openToSandboxes, CancellationToken cancellationToken) => method switch
    {
        McpCatalogMethods.List => IpcBody.Encode(await ListAsync(IpcBody.Decode<McpCatalogListBody>(body), cancellationToken).ConfigureAwait(false)),
        McpCatalogMethods.Show => IpcBody.Encode(await ShowAsync(IpcBody.Decode<McpCatalogShowBody>(body).Id, cancellationToken).ConfigureAwait(false)),
        McpCatalogMethods.Refresh => IpcBody.Encode(await RefreshAsync(body is { ValueKind: JsonValueKind.Object } given ? IpcBody.Decode<McpCatalogRefreshBody>(given) : new McpCatalogRefreshBody(), cancellationToken).ConfigureAwait(false)),
        McpCatalogMethods.Icon => IpcBody.Encode(await IconAsync(IpcBody.Decode<McpCatalogIconBody>(body), cancellationToken).ConfigureAwait(false)),
        McpCatalogMethods.Add => IpcBody.Encode(await AddAsync(from, IpcBody.Decode<McpCatalogAddBody>(body), home, openToSandboxes, cancellationToken).ConfigureAwait(false)),
        McpCatalogMethods.Update => IpcBody.Encode(await UpdateAsync(from, IpcBody.Decode<McpCatalogUpdateBody>(body), home, openToSandboxes, cancellationToken).ConfigureAwait(false)),
        _ => IpcBody.Encode(await SwitchAsync(IpcBody.Decode<McpSwitchBody>(body), cancellationToken).ConfigureAwait(false)),
    };

    /// <summary>A page of the catalog, each entry marked when it is added.</summary>
    public async Task<McpCatalogPageBody> ListAsync(McpCatalogListBody body, CancellationToken cancellationToken)
    {
        HashSet<string> enabled = await EnabledAsync(cancellationToken).ConfigureAwait(false);
        for (int attempt = 0; ; attempt++)
        {
            CatalogIndex index = await store.IndexAsync(cancellationToken).ConfigureAwait(false);
            CatalogSelection selection = CatalogSearch.Select(index, body, (time ?? TimeProvider.System).GetUtcNow());
            if (store.TryEntries(index, selection.Rows) is { } entries)
            {
                return new McpCatalogPageBody([.. entries.OfType<CatalogEntry>().Select(entry => Mark(entry, enabled))], [], selection.Total, Source, selection.Categories, selection.NextCursor);
            }

            if (attempt > 0)
            {
                throw new McpException(ErrorCodes.McpCatalogUnavailable, "The directory's copy on this PC changed while it was read. Open the directory again.");
            }
        }
    }

    /// <summary>The logo of one entry, for a row that is shown; none when this Host fetches no logos.</summary>
    public async Task<McpCatalogIconResultBody> IconAsync(McpCatalogIconBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CatalogEntry entry = await FindAsync(body.Id, cancellationToken).ConfigureAwait(false);
        return icons is null ? new McpCatalogIconResultBody(entry.Id) : await icons.ReadAsync(entry, body.Theme, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A reading has read <paramref name="read"/> servers: told every <see cref="ProgressStep"/>.</summary>
    public void OnProgress(int read)
    {
        int before = Interlocked.Exchange(ref _progress, read);
        if (read / ProgressStep > before / ProgressStep)
        {
            Changed?.Invoke(Source);
        }
    }

    /// <summary>One entry in full, for the review pane.</summary>
    public async Task<McpCatalogDetailBody> ShowAsync(string id, CancellationToken cancellationToken)
    {
        CatalogEntry entry = await FindAsync(id, cancellationToken).ConfigureAwait(false);
        HashSet<string> enabled = await EnabledAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<CatalogOption> options = CatalogOptions.Of(entry, await facts(cancellationToken).ConfigureAwait(false));
        return new McpCatalogDetailBody(
            Mark(entry, enabled),
            Note?.Invoke(entry.Id) is { Length: > 0 } note ? entry.Description.TrimEnd() + "\n\n" + note : entry.Description,
            [.. options.Select(static option => option.Body)],
            [],
            CatalogOptions.ToolsNote,
            CatalogOptions.Review,
            entry.Website,
            entry.Repository,
            entry.UpdatedAt?.ToString("O", CultureInfo.InvariantCulture),
            entry.Deprecated ? entry.StatusMessage ?? "Its publisher marked it deprecated." : null);
    }

    /// <summary>
    /// Reads the registry again, now, and answers when it was read; or, when <paramref name="body"/> says so, starts a reading only when
    /// the copy is stale and no reading runs, failed lately or is held back (offline, a metered connection; D-P8-55), and answers at
    /// once: that reading belongs to the Host, not to the request, so it goes on when the window that asked closes, and its progress and
    /// end are announced. The catalog is kept as it was when a reading fails.
    /// </summary>
    public async Task<McpCatalogSourceBody> RefreshAsync(McpCatalogRefreshBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.WhenStale)
        {
            if (!refresher.IsDue)
            {
                await store.IndexAsync(cancellationToken).ConfigureAwait(false);
                return store.IsStale && !refresher.IsRunning && refresher.HeldBack is { } why ? Source with { Note = why } : Source;
            }

            _ = Task.Run(() => ReadAsync(), CancellationToken.None);
            return Source with { Updating = true };
        }

        return await ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One reading of the registry, its start and end announced; a failure is kept in the source's note and, when asked, thrown.</summary>
    private async Task<McpCatalogSourceBody> ReadAsync(CancellationToken cancellationToken = default)
    {
        bool detached = !cancellationToken.CanBeCanceled;
        Interlocked.Exchange(ref _progress, 0);
        Changed?.Invoke(Source with { Updating = true });
        try
        {
            await refresher.RefreshAsync(cancellationToken).ConfigureAwait(false);
            return store.Source;
        }
        catch (Ag1Exception) when (detached)
        {
            // The reading nobody waits for: the store's note says why it failed, and its end is announced.
            return Source;
        }
        finally
        {
            Changed?.Invoke(Source);
        }
    }

    /// <summary>Adds a reviewed entry as a configured server, asked of the owner by <c>mcp.add</c>, and tests it at once.</summary>
    public async Task<McpCatalogAddedBody> AddAsync(ClientConnection from, McpCatalogAddBody body, Func<CancellationToken, Task<WorkspaceId>> home, Func<string, CancellationToken, Task> openToSandboxes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CatalogEntry entry = await FindAsync(body.Id, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<McpServerRow> servers = await catalog.Registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false);
        string name = body.Name ?? (links.ServerOf(entry.Id) is { } added && servers.Any(row => row.Enabled && string.Equals(row.Name, added, StringComparison.Ordinal))
            ? added
            : CatalogAdder.NameFor(entry, candidate => servers.Any(row => row.Enabled && string.Equals(row.Name, candidate, StringComparison.Ordinal))));
        return await AddAsync(from, entry, body.Option, name, body.Access, body.Values, body.WorkspaceId, before: null, home, openToSandboxes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds the catalog's newer version of a server added from it, in its place, as an addition is asked and tested.</summary>
    public async Task<McpCatalogAddedBody> UpdateAsync(ClientConnection from, McpCatalogUpdateBody body, Func<CancellationToken, Task<WorkspaceId>> home, Func<string, CancellationToken, Task> openToSandboxes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CatalogLink link = links.Of(body.Server) ?? throw Invalid($"MCP server '{body.Server}' was not added from the catalog, so the catalog has no newer version of it.");
        CatalogEntry entry = await FindAsync(link.Id, cancellationToken).ConfigureAwait(false);
        if (string.Equals(entry.Version, link.Version, StringComparison.Ordinal))
        {
            throw Invalid($"MCP server '{body.Server}' is at {link.Version}, the newest version the catalog lists. Refresh the catalog to look for a newer one.");
        }

        (_, McpServerDefinition before) = await catalog.Registry.ServerAsync(body.Server, cancellationToken).ConfigureAwait(false);
        return await AddAsync(from, entry, link.Option, body.Server, link.Access, body.Values, body.WorkspaceId, before, home, openToSandboxes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Turns a configured server off without removing it, or on again; one turned off is ended wherever it runs.</summary>
    public async Task<McpListBody> SwitchAsync(McpSwitchBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!(await EnabledAsync(cancellationToken).ConfigureAwait(false)).Contains(body.Server))
        {
            throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{body.Server}' is not registered; nothing was turned {(body.On ? "on" : "off")}.");
        }

        if (links.Switch(body.Server, body.On))
        {
            if (!body.On)
            {
                await catalog.Live.EndServerAsync(body.Server).ConfigureAwait(false);
            }

            catalog.Registry.Notify(body.Server, McpChanges.State);
        }

        return await mcp.ListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A server as <c>mcp.list</c> shows it, with whether it is off and where it came from in the catalog.</summary>
    public McpServerBody Describe(McpServerBody server)
    {
        ArgumentNullException.ThrowIfNull(server);
        CatalogLink? link = links.Of(server.Name);
        string? newer = link is not null && store.VersionOf(link.Id) is { } version && !string.Equals(version, link.Version, StringComparison.Ordinal) ? version : null;
        string? access = server.Tier switch
        {
            null => null,
            "T4" => McpCatalogAccess.Full,
            _ => McpCatalogAccess.Contained,
        };
        return server with { Off = links.IsOff(server.Name), CatalogId = link?.Id, CatalogVersion = link?.Version, UpdateVersion = newer, Access = access };
    }

    private async Task<McpCatalogAddedBody> AddAsync(ClientConnection from, CatalogEntry entry, string optionId, string name, string? access, IReadOnlyDictionary<string, string>? values, WorkspaceId? named, McpServerDefinition? before, Func<CancellationToken, Task<WorkspaceId>> home, Func<string, CancellationToken, Task> openToSandboxes, CancellationToken cancellationToken)
    {
        PackageFacts known = await facts(cancellationToken).ConfigureAwait(false);
        CatalogOption option = CatalogOptions.Of(entry, known).FirstOrDefault(candidate => string.Equals(candidate.Id, optionId, StringComparison.Ordinal))
            ?? throw Invalid($"'{optionId}' is not a way to connect to {entry.Name}; the review lists its ways.");
        WorkspaceId workspace = named ?? await home(cancellationToken).ConfigureAwait(false);
        if (option.Package is not null && string.Equals(CatalogAdder.AccessOf(option, access), McpCatalogAccess.Contained, StringComparison.Ordinal) && !known.RootContained)
        {
            // The folder packages are installed into is AG1 Sharp's own; sandboxes read it once the owner opens it to them, as a
            // toolchain is (asked once, for every package after).
            Directory.CreateDirectory(known.Root);
            await openToSandboxes(known.Root, cancellationToken).ConfigureAwait(false);
        }

        CatalogRegistration registration = await adder.PrepareAsync(entry, option, name, access, values ?? new Dictionary<string, string>(StringComparer.Ordinal), known, workspace, before, cancellationToken).ConfigureAwait(false);
        McpServerBody server;
        try
        {
            server = await mcp.RegisterAsync(from, registration.Body, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await adder.ForgetAsync(registration.Stored).ConfigureAwait(false);
            throw;
        }

        adder.Committed(registration.Stored);
        links.Link(name, new CatalogLink(entry.Id, entry.Version, option.Id, registration.Access, registration.Folder));
        McpTestResultBody test = await mcp.TestAsync(new McpTestBody(name, registration.Body.Stdio is null ? null : workspace), cancellationToken).ConfigureAwait(false);
        return new McpCatalogAddedBody(Describe(server), test, registration.Folder);
    }

    private async Task<CatalogEntry> FindAsync(string id, CancellationToken cancellationToken) =>
        await store.FindAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new McpException(ErrorCodes.McpCatalogEntryUnknown, $"The catalog has no server '{id}'. Search it again, or refresh it to read the registry.");

    private McpCatalogEntryBody Mark(CatalogEntry entry, HashSet<string> enabled)
    {
        string? installed = links.ServerOf(entry.Id) is { } server && enabled.Contains(server) ? server : null;
        bool newer = installed is not null && links.Of(installed) is { } link && !string.Equals(link.Version, entry.Version, StringComparison.Ordinal);
        return new McpCatalogEntryBody(
            entry.Id,
            entry.Name,
            CatalogText.Clean(entry.Description, CatalogText.Line) ?? entry.Description,
            entry.Publisher,
            entry.Version,
            entry.Initials,
            entry.Local,
            entry.Remote,
            entry.CredentialsRequired,
            installed,
            newer,
            entry.PublishedAt?.ToString("O", CultureInfo.InvariantCulture),
            entry.Deprecated,
            entry.Featured,
            entry.Stars);
    }

    private async Task<HashSet<string>> EnabledAsync(CancellationToken cancellationToken) =>
        [.. (await catalog.Registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false)).Where(static row => row.Enabled).Select(static row => row.Name)];

    private static McpException Invalid(string why) => new(ErrorCodes.McpRegistrationInvalid, why);
}
