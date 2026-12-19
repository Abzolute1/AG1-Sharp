using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Connections → MCP servers: the servers the Host knows in one framed list, each opened in place to test it, read its error output or
/// remove it; those turned off apart; and "Add a server" opened in place. Adding, testing, reading the error output and removing are the
/// owner's (<c>mcp.add</c>, <c>mcp.test</c>, <c>mcp.stderr</c>, <c>mcp.remove</c>); the Host asks before it adds or removes anything, and
/// what shows after is its answer. A secret typed for a server goes to the vault once (<c>secret.set</c>) and is named by reference only.
/// Since 2026-12-03: the list follows <c>mcp.changed</c>; a server is tested before it is added (<c>mcp.test</c>'s <c>Candidate</c>);
/// and a tool waiting for approval is approved here (<c>mcp.tool.approve</c>), the Host asking in the approval sheet.
/// </summary>
public sealed partial class McpServersViewModel : SettingsPageModel
{
    private readonly ReadAgain _changed;
    private readonly McpTestRunner _tests;

    public McpServersViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
        _changed = new ReadAgain(FollowAsync);
        _tests = new McpTestRunner(this, calls, ui);
    }

    /// <summary>What an MCP server is, in one plain sentence.</summary>
    public static string WhatItIs => "An MCP server is a small program or web address that gives the agent extra tools, such as searching your notes or a team wiki.";

    /// <summary>The servers that may be started, in the Host's order.</summary>
    public ObservableCollection<McpServerRow> Servers { get; } = [];

    /// <summary>The servers turned off: removed, or changed since they were added.</summary>
    public ObservableCollection<McpServerRow> TurnedOff { get; } = [];

    /// <summary>"Add a server".</summary>
    public McpAddForm Form { get; } = new();

    /// <summary>The granted folders a program can be tested in, as <c>workspace.list</c> gives them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderNames))]
    public partial IReadOnlyList<WorkspaceInfoBody> Folders { get; private set; } = [];

    /// <summary>The granted folders' names, for the choice of where to test a program.</summary>
    public IReadOnlyList<string> FolderNames { get; private set; } = [];

    /// <summary>Why this window changes nothing here, in plain words; empty for the owner's.</summary>
    public string ReadOnlyWords => CanChange ? string.Empty : "Only the owner's window can add, test or remove servers. This window shows them.";

    /// <summary>Why <paramref name="row"/> cannot be tested now, in plain words; null when it can.</summary>
    public string? TestBlock(McpServerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !CanChange ? "Only the owner's window can test a server."
            : !row.IsOn ? "It is turned off. Add it again to use it."
            : row.IsProgram && Folders.Count == 0 ? "A program is tested in a folder it may work in. Grant one in Folders and tools first."
            : row.IsProgram && _tests.FolderOf(row) is null ? "Choose a folder for this test."
            : null;
    }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        McpListBody listed = await Calls.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<WorkspaceInfoBody> folders;
        try
        {
            folders = (await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false)).Workspaces;
        }
        catch (HostCallException)
        {
            // Without the folders a program cannot be tested; the servers are still shown.
            folders = [];
        }

        Ui.Post(() =>
        {
            // The Host may reorder the list or remove a grant during refresh.
            var selected = Servers.Concat(TurnedOff).Where(static row => row.IsProgram)
                .Select(row => (Row: row, Id: _tests.FolderOf(row))).ToList();
            FolderNames = McpFolderNames.Of(folders);
            Folders = folders;
            List<WorkspaceInfoBody> current = [.. folders];
            foreach ((McpServerRow row, Domain.Ids.WorkspaceId? id) in selected)
            {
                row.FolderIndex = current.FindIndex(folder => folder.WorkspaceId == id);
            }

            Show(listed);
            if (!folders.Any(folder => folder.WorkspaceId == Form.TestFolder))
            {
                Form.TestFolder = folders.Count == 1 ? folders[0].WorkspaceId : null;
            }
        });
        return listed.Servers.Count == 0;
    }

    /// <summary>Opens or closes <paramref name="row"/>; opening reads its error output.</summary>
    public Task ToggleAsync(McpServerRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.IsOpen = !row.IsOpen;
        row.IsRemoving = false;
        return row.IsOpen && row.IsOn && CanChange ? ReadErrorsAsync(row, cancellationToken) : Task.CompletedTask;
    }

    /// <summary>Tests an existing server using its selected folder.</summary>
    public Task TestAsync(McpServerRow row, CancellationToken cancellationToken) => _tests.TestAsync(row, cancellationToken);

    /// <summary>Tests the current form without saving any changes.</summary>
    public Task TestFormAsync(IReadOnlyList<string> values, CancellationToken cancellationToken) => _tests.TestFormAsync(values, cancellationToken);

    /// <summary>
    /// Approves <paramref name="tool"/> of <paramref name="row"/>'s server for the agent, asking each time it runs; the Host asks the owner
    /// in the approval sheet first, over the server's tools read afresh, and the list then shows how it stands.
    /// </summary>
    public async Task<bool> ApproveAsync(McpServerRow row, McpToolLine tool, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(tool);
        if (!CanChange || !tool.Approvable || !row.IsOn || row.IsTesting)
        {
            return false;
        }

        if (row.IsProgram && Folders.Count == 0)
        {
            Ui.Post(() => Note = "A program's tool is approved in a folder it may work in. Grant one in Folders and tools first.");
            return false;
        }

        Ag1.Domain.Ids.WorkspaceId? folder = _tests.FolderOf(row);
        if (row.IsProgram && folder is null)
        {
            Ui.Post(() => Note = "Choose a folder before approving this tool.");
            return false;
        }

        return await SaveAsync(
            async () =>
            {
                _ = await Calls.CallAsync<McpToolApproveBody, McpCatalogBody>(UiMethods.McpToolApprove, new McpToolApproveBody(row.Name, tool.Name, folder), cancellationToken).ConfigureAwait(false);
                McpListBody listed = await Calls.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
                Ui.Post(() =>
                {
                    row.LastTest = null;
                    Show(listed);
                });
            },
            tool.Name + " is approved. The agent may use it, and asks you each time.").ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, UiMethods.McpChanged, StringComparison.Ordinal) && !IsLoading)
        {
            _changed.Ask();
        }
    }

    /// <summary>Reads <c>mcp.list</c> again after <c>mcp.changed</c>; a refusal leaves the list shown, and the next change reads again.</summary>
    private async Task FollowAsync()
    {
        try
        {
            McpListBody listed = await Calls.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody(), CancellationToken.None).ConfigureAwait(false);
            Ui.Post(() =>
            {
                Show(listed);
                State = State == SettingsPageState.Empty && listed.Servers.Count > 0 ? SettingsPageState.Ready : State;
            });
        }
        catch (HostCallException)
        {
            // The list shown stands.
        }
    }

    /// <summary>Reads what <paramref name="row"/>'s live instances wrote on their error output, newest last.</summary>
    public async Task ReadErrorsAsync(McpServerRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || row.IsReading)
        {
            return;
        }

        Ui.Post(() => row.IsReading = true);
        try
        {
            McpStderrResultBody read = await Calls.CallAsync<McpStderrBody, McpStderrResultBody>(UiMethods.McpStderr, new McpStderrBody(row.Name), cancellationToken).ConfigureAwait(false);
            string text = string.Join("\n\n", read.Entries.Select(static entry => entry.Text.TrimEnd()).Where(static text => text.Length > 0));
            Ui.Post(() => row.LiveErrors = text);
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
        }
        finally
        {
            Ui.Post(() => row.IsReading = false);
        }
    }

    /// <summary>"Remove": the first press asks, the second removes; the server is ended wherever it runs.</summary>
    public async Task RemoveAsync(McpServerRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange)
        {
            return;
        }

        if (!row.IsRemoving)
        {
            row.IsRemoving = true;
            return;
        }

        string name = row.Name;
        _ = await SaveAsync(
            async () =>
            {
                McpListBody listed = await Calls.CallAsync<McpRemoveBody, McpListBody>(UiMethods.McpRemove, new McpRemoveBody(name), cancellationToken).ConfigureAwait(false);
                Ui.Post(() =>
                {
                    row.IsRemoving = false;
                    Show(listed);
                });
            },
            name + " was removed. It no longer runs anywhere.").ConfigureAwait(false);
    }

    /// <summary>Opens or closes "Add a server"; opening starts from an empty form.</summary>
    public void ToggleForm()
    {
        if (Form.IsBusy || Form.IsTesting)
        {
            return;
        }

        bool open = !Form.IsOpen;
        Form.Reset();
        Form.IsOpen = open;
        ClearNote();
    }

    /// <summary>
    /// Adds the server the form describes, its secrets' <paramref name="values"/> (one per secret, in order) kept in the vault first, then
    /// tests it once added. A value is read once here, sent, and its bytes cleared; it is never kept.
    /// </summary>
    /// <returns>Whether the Host added it.</returns>
    public async Task<bool> AddAsync(IReadOnlyList<string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!CanChange || Form.IsBusy || Form.IsTesting)
        {
            return false;
        }

        if (Form.Check(values) is { } problem)
        {
            Form.Problem = problem;
            return false;
        }

        Ag1.Domain.Ids.WorkspaceId? testFolder = Form.TestFolder;
        string name = Form.Name.Trim();
        McpServerBody? added = await new McpRegistration(Calls, Ui).AddAsync(Form, values, cancellationToken).ConfigureAwait(false);
        return added is not null && await ShowAddedAsync(added, name, testFolder, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ShowAddedAsync(McpServerBody added, string name, Domain.Ids.WorkspaceId? testFolder, CancellationToken cancellationToken)
    {
        var shown = new TaskCompletionSource<McpServerRow?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui.Post(() =>
        {
            Form.IsBusy = false;
            Form.Reset();
            McpServerRow row = Keep(added);
            row.IsOpen = true;
            State = SettingsPageState.Ready;
            if (row.IsProgram)
            {
                int selected = Folders.ToList().FindIndex(folder => folder.WorkspaceId == testFolder);
                if (selected < 0 && (testFolder is not null || Folders.Count != 1))
                {
                    row.FolderIndex = -1;
                    Note = name + " was added. Choose a folder to test it.";
                    shown.SetResult(null);
                    return;
                }

                row.FolderIndex = Math.Max(0, selected);
            }

            Note = name + " was added. It is being tested now.";
            shown.SetResult(row);
        });
        if (await shown.Task.ConfigureAwait(false) is { } test)
        {
            await TestAsync(test, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Shows what <c>mcp.list</c> or <c>mcp.remove</c> answered, keeping each row's place, opening and last test.</summary>
    public void Show(McpListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Dictionary<string, McpServerRow> kept = Servers.Concat(TurnedOff).ToDictionary(static row => row.Name, StringComparer.Ordinal);
        Servers.Clear();
        TurnedOff.Clear();
        foreach (McpServerBody server in listed.Servers)
        {
            McpServerRow row = kept.TryGetValue(server.Name, out McpServerRow? existing) ? existing : new McpServerRow(server);
            if (!string.Equals(row.Body.IdentityDigest, server.IdentityDigest, StringComparison.Ordinal) || row.IsOn != server.Enabled)
            {
                row.ClearTest();
                row.LiveErrors = null;
            }

            row.Body = server;
            (server.Enabled ? Servers : TurnedOff).Add(row);
        }

        if (State == SettingsPageState.Ready && listed.Servers.Count == 0)
        {
            State = SettingsPageState.Empty;
        }
    }

    private McpServerRow Keep(McpServerBody server)
    {
        McpServerRow? row = Servers.Concat(TurnedOff).FirstOrDefault(shown => string.Equals(shown.Name, server.Name, StringComparison.Ordinal));
        if (row is null)
        {
            row = new McpServerRow(server);
        }
        else
        {
            _ = Servers.Remove(row);
            _ = TurnedOff.Remove(row);
            row.Body = server;
            row.LastTest = null;
            row.LiveErrors = null;
        }

        (server.Enabled ? Servers : TurnedOff).Add(row);
        return row;
    }
}
