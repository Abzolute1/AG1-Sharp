using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The panel's stop against a real Host (plan revision 95, design notes C39): a stop the Host refuses is said
/// in the panel and never escapes the click that sent it, which would end the app.
/// </summary>
public sealed class WorkListTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stop_the_Host_refuses_is_said_in_the_panel_and_does_not_escape()
    {
        await using HostBench host = await HostBench.StartAsync();
        TestClient owner = await host.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(host.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        await using HostConnection connection = await HostConnection.OpenAsync(await new BenchConnector(host.Options.PipeName).ConnectAsync(false, Ct) ?? throw new InvalidOperationException(), IpcProtocol.OwnerRole, "test-desktop", static _ => ValueTask.CompletedTask, Ct);
        var ui = new InlineUi();
        var work = new WorkList(connection, ui, session.SessionId);

        await work.StopAsync(new WorkRow(WorkRow.Task, "not-a-job", "npm run watch", WorkStates.Running, DateTimeOffset.UnixEpoch), Ct);

        Assert.StartsWith("npm run watch was not stopped. ", ui.Read(() => work.Notice), StringComparison.Ordinal);
        Assert.Empty(ui.Read(() => work.Tasks));
    }
}
