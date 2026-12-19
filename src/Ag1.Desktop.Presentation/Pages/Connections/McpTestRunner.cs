using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Displays a test result only while it describes the current server, form and workspace.</summary>
internal sealed class McpTestRunner(McpServersViewModel page, ISettingsCalls calls, IUiDispatcher ui)
{
    private McpAddForm Form => page.Form;
    private IReadOnlyList<WorkspaceInfoBody> Folders => page.Folders;

    public WorkspaceId? FolderOf(McpServerRow row) =>
        row.IsProgram && row.FolderIndex >= 0 && row.FolderIndex < Folders.Count ? Folders[row.FolderIndex].WorkspaceId : null;

    private static string Explain(Exception refused) => refused is HostCallException host
        ? SettingsPageModel.Plain(host)
        : "The connection was interrupted. Reconnect and try again.";

    /// <summary>Starts <paramref name="row"/> apart from any session and shows how it went; a program in the folder chosen for it.</summary>
    public async Task TestAsync(McpServerRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsTesting)
        {
            return;
        }

        if (page.TestBlock(row) is { } blocked)
        {
            ui.Post(() => row.TestProblem = blocked);
            return;
        }

        WorkspaceId? folder = row.IsProgram ? FolderOf(row) : null;
        string identity = row.Body.IdentityDigest;
        bool StillCurrent() => row.IsOn && string.Equals(identity, row.Body.IdentityDigest, StringComparison.Ordinal) && FolderOf(row) == folder;
        ui.Post(() => (row.IsTesting, row.TestProblem, row.LastTest) = (true, string.Empty, null));
        try
        {
            McpTestResultBody result = await calls.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody(row.Name, folder), cancellationToken).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (StillCurrent())
                {
                    row.LastTest = result;
                }
            });
        }
        catch (Exception refused) when (refused is HostCallException or IOException or ObjectDisposedException)
        {
            ui.Post(() =>
            {
                if (StillCurrent())
                {
                    row.TestProblem = Explain(refused);
                }
            });
        }
        finally
        {
            ui.Post(() => row.IsTesting = false);
        }
    }

    /// <summary>
    /// Tests the server the form describes before it is added: nothing is stored or asked, and its tools are listed as waiting for
    /// approval. A program is tested in the chosen folder; a server with a key is tested once it is added.
    /// </summary>
    public async Task TestFormAsync(IReadOnlyList<string> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!page.CanChange || Form.IsTesting || Form.IsBusy)
        {
            return;
        }

        WorkspaceId? selected = Form.IsProgram ? Form.TestFolder : null;
        string? blocked = Form.TestBlock ?? Form.Check(values)
            ?? (Form.IsProgram && Folders.Count == 0 ? "A program is tested in a folder it may work in. Grant one in Folders and tools first." : null)
            ?? (Form.IsProgram && !Folders.Any(folder => folder.WorkspaceId == selected) ? "Choose a folder for this test." : null);
        if (blocked is not null)
        {
            ui.Post(() => Form.Problem = blocked);
            return;
        }

        int revision = Form.Revision;
        var body = new McpTestBody(Form.Name.Trim(), selected, Form.Body());
        ui.Post(() => (Form.IsTesting, Form.Problem, Form.LastTest) = (true, string.Empty, null));
        try
        {
            McpTestResultBody result = await calls.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, body, cancellationToken).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (revision == Form.Revision)
                {
                    Form.LastTest = result;
                }
            });
        }
        catch (Exception refused) when (refused is HostCallException or IOException or ObjectDisposedException)
        {
            ui.Post(() =>
            {
                if (revision == Form.Revision)
                {
                    Form.Problem = "It was not tested. " + Explain(refused);
                }
            });
        }
        finally
        {
            ui.Post(() => Form.IsTesting = false);
        }
    }
}
