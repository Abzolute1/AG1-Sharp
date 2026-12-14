using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// MCP servers → Discover (the owner's request of 2026-12-03: "an entire searchable catalog where I can just pick and choose"): the
/// Host's directory (<c>mcp.catalog.list</c>) a page at a time, searched by words and a category, each entry marked when it is added; one
/// entry opened for review (<c>mcp.catalog.show</c>: each way to connect, what it needs, how it would run, with the Host's own words for a
/// choice not available here); "Add and test" (<c>mcp.catalog.add</c>, which the owner approves in the approval sheet); reading the
/// registry again on request, and on opening when the copy is the shipped one or a day old (<c>mcp.catalog.refresh</c>, D-P8-55), with a
/// quiet line while it reads; each shown row's logo (<see cref="Logos"/>, D-P8-56); a newer version (<c>mcp.catalog.update</c>) and a
/// server turned off or on (<c>mcp.switch</c>). Everything the registry says is shown as text, never followed.
/// </summary>
public sealed partial class McpCatalogViewModel : SettingsPageModel
{
    /// <summary>How many entries a page holds.</summary>
    public const int PageSize = 25;

    public McpCatalogViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
        Logos = new CatalogLogos((id, theme, cancellationToken) => Calls.CallAsync<McpCatalogIconBody, McpCatalogIconResultBody>(McpCatalogMethods.Icon, new McpCatalogIconBody(id, theme), cancellationToken), ui);
    }

    /// <summary>The logos of the rows shown, asked as rows show them.</summary>
    public CatalogLogos Logos { get; }

    /// <summary>The clock a source line is said against: the system's, unless a test sets it.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The entries shown, in the Host's rank, page after page.</summary>
    public ObservableCollection<McpCatalogEntryBody> Entries { get; } = [];

    /// <summary>The categories, each with its count, "all" first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<McpCatalogCategoryBody> Categories { get; private set; } = [];

    /// <summary>Where the directory was read from and when.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceLine))]
    public partial McpCatalogSourceBody? Source { get; private set; }

    /// <summary>Whether the registry is being read, because the directory was opened on an old copy or the button asked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceLine))]
    public partial bool IsUpdating { get; private set; }

    /// <summary>How many entries match.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreWords))]
    public partial int Total { get; private set; }

    /// <summary>The page after the last shown; null when the last is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreWords))]
    public partial string? NextCursor { get; private set; }

    /// <summary>The words searched for.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>The category shown, one of <see cref="McpCatalogCategories"/> or the Host's own.</summary>
    public string Category { get; private set; } = McpCatalogCategories.All;

    /// <summary>The entry open for review; null when none is.</summary>
    [ObservableProperty]
    public partial McpCatalogDetailBody? Open { get; private set; }

    /// <summary>Whether something is being added, read again or updated.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>The last addition's test: how it went, in the Host's words; null before one.</summary>
    [ObservableProperty]
    public partial McpCatalogAddedBody? Added { get; private set; }

    /// <summary>
    /// The directory's line: "Directory · 1,142 servers · shipped with AG1 Sharp, as of 3 Dec", "… · updated from the MCP registry today at
    /// 13:20", or, while a reading runs, "… · updating from the MCP registry, 12,000 read so far".
    /// </summary>
    public string SourceLine => Source is not { } source ? "Directory" : "Directory · " + Count(source.Count) + " · " + Origin(source, IsUpdating || source.Updating, Clock.GetLocalNow());

    /// <summary>"Show 223 more"; empty when every entry that matches is shown.</summary>
    public string MoreWords => NextCursor is null || Total <= Entries.Count ? string.Empty : "Show " + (Total - Entries.Count).ToString("N0", CultureInfo.InvariantCulture) + " more";

    /// <summary>
    /// What a person reads under an entry's name to choose: "upstash · Remote or on this PC · Needs a key · 65.8k stars". Its version is
    /// left out, as is when it was published: neither helps to choose, and the review shows the version.
    /// </summary>
    public static IReadOnlyList<string> Meta(McpCatalogEntryBody entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string where = (entry.Remote, entry.Local) switch
        {
            (true, true) => "Remote or on this PC",
            (true, false) => "Remote",
            (false, true) => "On this PC",
            _ => string.Empty,
        };
        return [entry.Publisher, where, entry.CredentialsRequired ? "Needs a key" : string.Empty, Stars(entry.Stars), entry.Deprecated ? "No longer maintained" : string.Empty];
    }

    /// <summary>"1 star", "950 stars", "12.3k stars", "199k stars"; empty for none.</summary>
    public static string Stars(int stars) => stars switch
    {
        <= 0 => string.Empty,
        1 => "1 star",
        < 1_000 => stars.ToString(CultureInfo.InvariantCulture) + " stars",
        < 100_000 => (Math.Floor(stars / 100.0) / 10).ToString("0.#", CultureInfo.InvariantCulture) + "k stars",
        _ => (stars / 1_000).ToString(CultureInfo.InvariantCulture) + "k stars",
    };

    /// <summary>
    /// Shows the directory as the page is opened, then reads the registry in the background when the copy is the shipped one or a day old
    /// (D-P8-55): the rows shown stay usable, the source line says it is updating (as the Host announces it), and a failure is said in
    /// one sentence. The Host decides whether the copy is old enough, so that two windows or a failed reading do not read it twice.
    /// </summary>
    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        await UpdateIfStaleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks the Host to read the registry if the copy is the shipped one or a day old; nothing for a window that may not.</summary>
    public Task UpdateIfStaleAsync(CancellationToken cancellationToken) =>
        CanChange ? UpdateDirectoryAsync(whenStale: true, cancellationToken) : Task.CompletedTask;

    /// <summary>Searches again for <paramref name="query"/> in <paramref name="category"/>, from the first page.</summary>
    public Task SearchAsync(string query, string category, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(category);
        (Query, Category) = (query.Trim(), category);
        return LoadAsync(cancellationToken);
    }

    /// <summary>The next page, after the entries shown.</summary>
    public async Task MoreAsync(CancellationToken cancellationToken)
    {
        if (NextCursor is not { } cursor)
        {
            return;
        }

        try
        {
            McpCatalogPageBody page = await Calls.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, Request(cursor), cancellationToken).ConfigureAwait(false);
            Ui.Post(() => Show(page, append: true));
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
        }
    }

    /// <summary>Opens <paramref name="entry"/> for review, or closes it when it is open.</summary>
    public async Task ReviewAsync(McpCatalogEntryBody entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.Equals(Open?.Entry.Id, entry.Id, StringComparison.Ordinal))
        {
            Open = null;
            return;
        }

        try
        {
            McpCatalogDetailBody detail = await Calls.CallAsync<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, new McpCatalogShowBody(entry.Id), cancellationToken).ConfigureAwait(false);
            Ui.Post(() => (Open, Added) = (detail, null));
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
        }
    }

    /// <summary>Closes the entry open for review.</summary>
    public void Close() => Open = null;

    /// <summary>
    /// Adds the open entry by <paramref name="option"/>, run as <paramref name="access"/>, with <paramref name="values"/> for its inputs
    /// (secrets go to the vault and are never shown again): the Host asks the owner first, then tests it at once. True when it was added.
    /// </summary>
    public async Task<bool> AddAsync(string option, string? access, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken)
    {
        if (Open is not { } open || IsBusy)
        {
            return false;
        }

        IsBusy = true;
        McpCatalogAddedBody? added = null;
        bool kept = await SaveAsync(
            async () => added = await Calls.CallAsync<McpCatalogAddBody, McpCatalogAddedBody>(McpCatalogMethods.Add, new McpCatalogAddBody(open.Entry.Id, option, values.Count > 0 ? values : null, access), cancellationToken).ConfigureAwait(false),
            open.Entry.Name + " is added.").ConfigureAwait(false);
        Ui.Post(() =>
        {
            IsBusy = false;
            if (added is { } result)
            {
                (Added, Note) = (result, AddedWords(open.Entry.Name, result));
            }
        });
        if (kept)
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        return kept;
    }

    /// <summary>Reads the registry again, now, as the refresh button asks.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken) => UpdateDirectoryAsync(whenStale: false, cancellationToken);

    /// <summary>Adds the newer catalog version of <paramref name="server"/> in its place; the Host asks the owner first.</summary>
    public Task<bool> UpdateAsync(string server, CancellationToken cancellationToken) =>
        SaveAsync(() => Calls.CallAsync<McpCatalogUpdateBody, McpCatalogAddedBody>(McpCatalogMethods.Update, new McpCatalogUpdateBody(server), cancellationToken), server + " is updated.");

    /// <summary>Turns <paramref name="server"/> off without removing it, or on again.</summary>
    public Task<bool> SwitchAsync(string server, bool on, CancellationToken cancellationToken) =>
        SaveAsync(() => Calls.CallAsync<McpSwitchBody, McpListBody>(McpCatalogMethods.Switch, new McpSwitchBody(server, on), cancellationToken), on ? server + " is on." : server + " is off. Nothing starts it until you turn it on.");

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind != EnvelopeKind.Event || !string.Equals(envelope.Method, McpCatalogMethods.Changed, StringComparison.Ordinal) || IsLoading)
        {
            return;
        }

        McpCatalogSourceBody changed = IpcBody.Decode<McpCatalogSourceBody>(envelope.Body);
        if (changed.Updating)
        {
            // A reading goes on: only the line changes, so that the rows and the place in them stay.
            Ui.Post(() => (Source, IsUpdating) = (changed, true));
            return;
        }

        Ui.Post(() =>
        {
            // A reading that ended with the copy's date as it was failed: the Host's sentence says why, as an asked reading's answer does.
            if (IsUpdating && changed.Note is { } why && string.Equals(changed.FetchedAt, Source?.FetchedAt, StringComparison.Ordinal))
            {
                Note = why;
            }

            IsUpdating = false;
        });
        _ = LoadAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        McpCatalogPageBody page = await Calls.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, Request(null), cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Show(page, append: false));
        return page.Total == 0 && Query.Length == 0 && string.Equals(Category, McpCatalogCategories.All, StringComparison.Ordinal);
    }

    /// <summary>Shows a page the Host answered, after the entries shown or in their place.</summary>
    public void Show(McpCatalogPageBody page, bool append)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!append)
        {
            Entries.Clear();
        }

        foreach (McpCatalogEntryBody entry in page.Entries)
        {
            Entries.Add(entry);
        }

        (Categories, Source, Total, NextCursor) = (page.Categories, page.Source, page.Total, page.NextCursor);
    }

    /// <summary>What an addition came to, in plain words: tested and working with its tools to approve, or what failed.</summary>
    public static string AddedWords(string name, McpCatalogAddedBody added)
    {
        ArgumentNullException.ThrowIfNull(added);
        return added.Test.Ok
            ? name + " is added and answered its test with " + added.Test.Tools.Count.ToString(CultureInfo.InvariantCulture) + (added.Test.Tools.Count == 1 ? " tool" : " tools") + ". Approve the tools you want the agent to use under Installed."
            : name + " is added, but its test failed" + (added.Test.FailedAt is { } step ? " at " + step : string.Empty) + ": " + added.Test.Summary.TrimEnd('.') + ".";
    }

    /// <summary>
    /// Where the copy came from and when, in words that read naturally against <paramref name="now"/>: "shipped with AG1 Sharp, as of 3 Dec",
    /// "updated from the MCP registry today at 13:20", "updating from the MCP registry, 12,000 read so far".
    /// </summary>
    public static string Origin(McpCatalogSourceBody source, bool updating, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (updating)
        {
            return "updating from the MCP registry" + (source.Progress > 0 ? ", " + source.Progress.ToString("N0", CultureInfo.InvariantCulture) + " read so far" : string.Empty);
        }

        if (!DateTimeOffset.TryParse(source.FetchedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset at))
        {
            return source.Bundled ? "shipped with AG1 Sharp" : "from the MCP registry";
        }

        DateTime local = at.ToOffset(now.Offset).DateTime;
        DateTime today = now.DateTime.Date;
        bool recent = local.Date == today || local.Date == today.AddDays(-1);
        string day = local.Date == today ? "today" : local.Date == today.AddDays(-1) ? "yesterday" : local.ToString(local.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
        return source.Bundled
            ? "shipped with AG1 Sharp, as of " + day
            : "updated from the MCP registry " + (recent ? day + " at " + local.ToString("HH:mm", CultureInfo.InvariantCulture) : "on " + day);
    }

    /// <summary>Reads the registry, the page staying usable; then shows what was read, or says in one sentence why it was not.</summary>
    private async Task UpdateDirectoryAsync(bool whenStale, CancellationToken cancellationToken)
    {
        if (!whenStale)
        {
            Ui.Post(() => IsUpdating = true);
        }

        string? before = Source?.FetchedAt;
        McpCatalogSourceBody? read = null;
        try
        {
            read = await Calls.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(whenStale), cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
        }

        Ui.Post(() =>
        {
            IsUpdating = read is { Updating: true };
            if (whenStale && read is { Updating: false, Stale: true, Note: { } why })
            {
                // An old copy not read again now (offline, a metered connection, a reading that failed lately): the line says why.
                Note = why;
            }
        });
        if (read is { Updating: false } && (!whenStale || !string.Equals(read.FetchedAt, before, StringComparison.Ordinal)))
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static string Count(int count) => count == 1 ? "1 server" : count.ToString("N0", CultureInfo.InvariantCulture) + " servers";

    private McpCatalogListBody Request(string? cursor) => new(Query.Length > 0 ? Query : null, Category, cursor, PageSize);
}
