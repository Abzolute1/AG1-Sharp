using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

// The MCP catalog (the owner's request of 2026-12-03): a searchable directory of servers to pick from, read from a snapshot this build
// ships and from the official MCP registry, read when the owner opens the directory and the copy is a day old (D-P8-55) or asks. Each
// shown row's logo is fetched and decoded by the Host (D-P8-56). Everything the registry says is untrusted text: bounded, without markup,
// shown to a person and never to a model.

/// <summary>The methods of the MCP catalog and of switching a configured server off and on.</summary>
public static class McpCatalogMethods
{
    /// <summary>The catalog's entries, filtered by words and a category, ranked, a page at a time, each marked when it is already added.</summary>
    public const string List = "mcp.catalog.list";

    /// <summary>One entry in full, for the review pane: who publishes it, each way to connect, what each needs and how it would run.</summary>
    public const string Show = "mcp.catalog.show";

    /// <summary>
    /// Owner only: reads the registry again, now; or, with <see cref="McpCatalogRefreshBody.WhenStale"/>, only when the copy held is the
    /// shipped one or older than a day (opening the directory is the ask, D-P8-55).
    /// </summary>
    public const string Refresh = "mcp.catalog.refresh";

    /// <summary>
    /// Owner only: the logo of one entry, for a row that is shown: from the Host's cache or, the first time, fetched by the Host from the
    /// record's own icon, else its GitHub owner's avatar, else its website's icon (D-P8-56). Absent when none can be found.
    /// </summary>
    public const string Icon = "mcp.catalog.icon";

    /// <summary>
    /// Owner only: turns a reviewed entry into a configured server through <c>mcp.add</c>, which asks the owner first; installs a local
    /// package first when the way chosen needs one (asked too), stores the credentials given in the vault, and tests the server at once.
    /// </summary>
    public const string Add = "mcp.catalog.add";

    /// <summary>Owner only: adds a configured server's newer catalog version in its place, as an addition does; never done unasked.</summary>
    public const string Update = "mcp.catalog.update";

    /// <summary>Owner only: turns a configured server off without removing it, or on again.</summary>
    public const string Switch = "mcp.switch";

    /// <summary>Event: the catalog was read again; the body is a <see cref="McpCatalogSourceBody"/>. Not durable.</summary>
    public const string Changed = "mcp.catalog.changed";

    /// <summary>Every method of this family.</summary>
    public static IReadOnlyList<string> All { get; } = [List, Show, Refresh, Icon, Add, Update, Switch];

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [Refresh, Icon, Add, Update, Switch];
}

/// <summary>The categories an entry can be found under.</summary>
public static class McpCatalogCategories
{
    /// <summary>Every entry.</summary>
    public const string All = "all";

    /// <summary>Entries of the curated list GitHub keeps, ranked by how many people starred their repositories.</summary>
    public const string Featured = "featured";

    /// <summary>Entries reached over the internet at the publisher's address.</summary>
    public const string Remote = "remote";

    /// <summary>Entries installed and run on this PC.</summary>
    public const string Local = "local";

    /// <summary>Entries that work without a key or token.</summary>
    public const string NoCredentials = "no-credentials";

    /// <summary>Entries first published in the last thirty days, newest first.</summary>
    public const string New = "new";

    /// <summary>Every category, in the order a menu offers them.</summary>
    public static IReadOnlyList<string> Every { get; } = [All, Featured, Local, Remote, NoCredentials, New];
}

/// <summary>The ways a local server may run, as the owner chooses at review.</summary>
public static class McpCatalogAccess
{
    /// <summary>In a sandbox: the session's folder, no internet.</summary>
    public const string Contained = "contained";

    /// <summary>In a sandbox with internet to the hosts the entry declares, through the Host.</summary>
    public const string Internet = "internet";

    /// <summary>As the user, with the user's full rights.</summary>
    public const string Full = "full";
}

/// <summary><c>mcp.catalog.list</c>'s request.</summary>
/// <param name="Query">Words to look for in names, publishers and descriptions; every word must be found. Null or empty for all.</param>
/// <param name="Category">One of <see cref="McpCatalogCategories"/>; <c>all</c> when null.</param>
/// <param name="Cursor">Where the page starts, as the previous page's <c>NextCursor</c> gave it; null for the first.</param>
/// <param name="Limit">How many entries a page holds, 1 to 100; 30 when null.</param>
public sealed record McpCatalogListBody(string? Query = null, string? Category = null, string? Cursor = null, int? Limit = null);

/// <summary><c>mcp.catalog.list</c>'s answer.</summary>
/// <param name="Entries">
/// This page, best match first; with no words, the curated list first in its rank, then servers of publishers the registry checked by
/// their domain, then the rest; in <see cref="McpCatalogCategories.New"/>, newest first.
/// </param>
/// <param name="Recent">Kept for older clients and always empty since 2026-12-03: the newest servers are a category of their own.</param>
/// <param name="Total">How many entries match, on every page.</param>
/// <param name="NextCursor">Where the next page starts; null on the last.</param>
/// <param name="Source">Where the entries come from and when they were read.</param>
/// <param name="Categories">The categories with how many entries each holds.</param>
public sealed record McpCatalogPageBody(IReadOnlyList<McpCatalogEntryBody> Entries, IReadOnlyList<McpCatalogEntryBody> Recent, int Total, McpCatalogSourceBody Source, IReadOnlyList<McpCatalogCategoryBody> Categories, string? NextCursor = null);

/// <summary>One entry as a list shows it.</summary>
/// <param name="Id">Its name in the registry, such as <c>io.github.upstash/context7</c>: its key.</param>
/// <param name="Name">The name a person reads.</param>
/// <param name="Description">One line, at most 200 characters, plain text.</param>
/// <param name="Publisher">Who publishes it, from the registry's name: the GitHub account or the domain.</param>
/// <param name="Version">Its version.</param>
/// <param name="Initials">Two letters to show when there is no logo.</param>
/// <param name="Local">Whether it can be installed and run on this PC.</param>
/// <param name="Remote">Whether it can be reached at the publisher's address.</param>
/// <param name="CredentialsRequired">Whether every way to connect needs a key or token.</param>
/// <param name="Installed">The name of the configured server added from it, or null.</param>
/// <param name="UpdateAvailable">Whether the server added from it has an older version than this.</param>
/// <param name="PublishedAt">When it was first published, ISO 8601; null when not known.</param>
/// <param name="Deprecated">Whether its publisher marked it deprecated.</param>
/// <param name="Featured">Whether it is on the curated list GitHub keeps.</param>
/// <param name="Stars">How many people starred its repository, as the curated list counted when this build's copy was made; 0 when not known.</param>
public sealed record McpCatalogEntryBody(string Id, string Name, string Description, string Publisher, string Version, string Initials, bool Local, bool Remote, bool CredentialsRequired, string? Installed = null, bool UpdateAvailable = false, string? PublishedAt = null, bool Deprecated = false, bool Featured = false, int Stars = 0);

/// <summary>Where the catalog's entries come from.</summary>
/// <param name="Name">The source in words, such as "Official MCP registry".</param>
/// <param name="Address">Its address.</param>
/// <param name="FetchedAt">When it was read, ISO 8601; for the shipped copy, when the copy was made.</param>
/// <param name="Bundled">Whether the entries are the snapshot this build ships, read before any refresh.</param>
/// <param name="Count">How many entries it holds.</param>
/// <param name="Note">What a person should know, such as why the last refresh failed; null for nothing.</param>
/// <param name="Stale">Whether the copy is the shipped one or older than a day, so that opening the directory reads the registry.</param>
/// <param name="Updating">Whether the registry is being read now.</param>
/// <param name="Progress">While it is, how many servers the reading has read so far.</param>
public sealed record McpCatalogSourceBody(string Name, string Address, string FetchedAt, bool Bundled, int Count, string? Note = null, bool Stale = false, bool Updating = false, int Progress = 0);

/// <summary><c>mcp.catalog.refresh</c>'s request; an empty body reads the registry now.</summary>
/// <param name="WhenStale">
/// True to read it only when the copy is the shipped one or older than a day, and no reading of this kind failed in the last six hours:
/// what opening the directory sends. Answered at once with the source as it is when no reading is needed.
/// </param>
public sealed record McpCatalogRefreshBody(bool WhenStale = false);

/// <summary>The colour schemes a logo can be asked for.</summary>
public static class McpCatalogThemes
{
    /// <summary>A dark window: a logo drawn for dark backgrounds is chosen first.</summary>
    public const string Dark = "dark";

    /// <summary>A light window: a logo drawn for light backgrounds is chosen first.</summary>
    public const string Light = "light";
}

/// <summary><c>mcp.catalog.icon</c>'s request.</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Theme">One of <see cref="McpCatalogThemes"/>; dark when null.</param>
public sealed record McpCatalogIconBody(string Id, string? Theme = null);

/// <summary><c>mcp.catalog.icon</c>'s answer.</summary>
/// <param name="Id">The entry asked about.</param>
/// <param name="Icon">
/// The logo as <paramref name="Size"/> by <paramref name="Size"/> pixels of premultiplied BGRA, in base64, decoded by the Host; absent
/// when none could be found or read, the Host is offline, or icons are turned off (a client shows the entry's initials instead).
/// </param>
/// <param name="Size">The logo's width and height in pixels; 0 without one.</param>
/// <param name="From">Where it came from: <c>record</c> (the server's own), <c>github</c> (its owner's avatar) or <c>site</c> (its website's icon); null without one.</param>
public sealed record McpCatalogIconResultBody(string Id, string? Icon = null, int Size = 0, string? From = null);

/// <summary>A category and how many entries it holds.</summary>
/// <param name="Id">One of <see cref="McpCatalogCategories"/>.</param>
/// <param name="Label">Its name in words.</param>
/// <param name="Count">How many entries it holds.</param>
public sealed record McpCatalogCategoryBody(string Id, string Label, int Count);

/// <summary><c>mcp.catalog.show</c>'s request.</summary>
/// <param name="Id">The entry's id.</param>
public sealed record McpCatalogShowBody(string Id);

/// <summary><c>mcp.catalog.show</c>'s answer: what the review pane shows before anything is added.</summary>
/// <param name="Entry">The entry as a list shows it.</param>
/// <param name="About">Its full description, at most 1,000 characters, plain text.</param>
/// <param name="Website">Its website, https only; null when it names none.</param>
/// <param name="Repository">Its source repository, https only; null when it names none.</param>
/// <param name="UpdatedAt">When the registry last changed it, ISO 8601; null when not known.</param>
/// <param name="StatusNote">Why it is deprecated, in its publisher's words; null when it is not.</param>
/// <param name="Options">Each way to connect, remote first.</param>
/// <param name="Tools">The tools the registry lists for it; the registry lists none today, so this is empty until it is tested.</param>
/// <param name="ToolsNote">What a person is told about its tools before it is tested.</param>
/// <param name="Review">The pane's lead, in plain words: nothing connects until the setup is reviewed.</param>
public sealed record McpCatalogDetailBody(McpCatalogEntryBody Entry, string About, IReadOnlyList<McpCatalogOptionBody> Options, IReadOnlyList<string> Tools, string ToolsNote, string Review, string? Website = null, string? Repository = null, string? UpdatedAt = null, string? StatusNote = null);

/// <summary>One way to connect to an entry.</summary>
/// <param name="Id">Its id, which <c>mcp.catalog.add</c> names: <c>remote-1</c>, <c>local-1</c> and so on.</param>
/// <param name="Kind"><c>remote</c> or <c>local</c>.</param>
/// <param name="Label">Its name in words, such as "Remote server (streamable HTTP)" or "npm package @upstash/context7-mcp 4.9.3".</param>
/// <param name="Summary">What choosing it does, in one or two plain sentences.</param>
/// <param name="Supported">Whether AG1 Sharp can add it.</param>
/// <param name="Unsupported">Why not, in plain words; null when it can.</param>
/// <param name="Address">The address a remote server is reached at; null for a package.</param>
/// <param name="Package">The package and its exact version; null for a remote server.</param>
/// <param name="Runtime">What runs a package: <c>node</c>, <c>python (uv)</c> or <c>docker</c>; null for a remote server.</param>
/// <param name="Access">For a package, how it may run, each with its risk in one line; empty for a remote server.</param>
/// <param name="Inputs">What the owner gives: keys, tokens, settings.</param>
/// <param name="Needs">What must be on this PC first, in words, and whether it is; null when nothing.</param>
public sealed record McpCatalogOptionBody(string Id, string Kind, string Label, string Summary, bool Supported, IReadOnlyList<McpCatalogAccessBody> Access, IReadOnlyList<McpCatalogInputBody> Inputs, string? Unsupported = null, string? Address = null, string? Package = null, string? Runtime = null, string? Needs = null);

/// <summary>One way a local server may run.</summary>
/// <param name="Id">One of <see cref="McpCatalogAccess"/>.</param>
/// <param name="Label">Its name in words.</param>
/// <param name="Risk">What it may do, in one line.</param>
/// <param name="Available">Whether it can be chosen for this entry on this PC.</param>
/// <param name="Why">Why it cannot, in plain words; null when it can.</param>
/// <param name="Recommended">Whether it is the choice offered first.</param>
public sealed record McpCatalogAccessBody(string Id, string Label, string Risk, bool Available, string? Why = null, bool Recommended = false);

/// <summary>One thing the owner gives when adding an entry.</summary>
/// <param name="Name">The name <c>mcp.catalog.add</c>'s values use for it.</param>
/// <param name="Kind"><c>header</c>, <c>variable</c> (an environment variable), <c>argument</c> or <c>address</c> (a part of the address).</param>
/// <param name="Description">What it is, in its publisher's words, plain text; null when none is given.</param>
/// <param name="Required">Whether it must be given.</param>
/// <param name="Secret">Whether it is a key or token: kept in the vault, never shown again.</param>
/// <param name="Default">The value used when none is given; null for none. Never set for a secret.</param>
/// <param name="Choices">The only values it takes; null for any.</param>
public sealed record McpCatalogInputBody(string Name, string Kind, bool Required, bool Secret, string? Description = null, string? Default = null, IReadOnlyList<string>? Choices = null);

/// <summary><c>mcp.catalog.add</c>'s request.</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Option">The way to connect chosen, as <c>mcp.catalog.show</c> named it.</param>
/// <param name="Values">The inputs given, by name; a secret's value goes to the vault and is cleared here.</param>
/// <param name="Access">For a package, one of <see cref="McpCatalogAccess"/>; the recommended one when null.</param>
/// <param name="Name">The configured server's name; derived from the entry when null.</param>
/// <param name="WorkspaceId">The folder a local server is tested in; the Host's own folder when null.</param>
public sealed record McpCatalogAddBody(string Id, string Option, IReadOnlyDictionary<string, string>? Values = null, string? Access = null, string? Name = null, WorkspaceId? WorkspaceId = null);

/// <summary><c>mcp.catalog.add</c>'s and <c>mcp.catalog.update</c>'s answer.</summary>
/// <param name="Server">The configured server, as <c>mcp.list</c> shows it.</param>
/// <param name="Test">The test run at once, with its tools and how each stands.</param>
/// <param name="Installed">Where a package was installed, or null for a remote server.</param>
public sealed record McpCatalogAddedBody(McpServerBody Server, McpTestResultBody Test, string? Installed = null);

/// <summary><c>mcp.catalog.update</c>'s request.</summary>
/// <param name="Server">The configured server's name.</param>
/// <param name="Values">Inputs the newer version needs that the older did not; null for none.</param>
/// <param name="WorkspaceId">The folder a local server is tested in; the Host's own folder when null.</param>
public sealed record McpCatalogUpdateBody(string Server, IReadOnlyDictionary<string, string>? Values = null, WorkspaceId? WorkspaceId = null);

/// <summary><c>mcp.switch</c>'s request.</summary>
/// <param name="Server">The configured server's name.</param>
/// <param name="On">True to turn it on, false to turn it off.</param>
public sealed record McpSwitchBody(string Server, bool On);
