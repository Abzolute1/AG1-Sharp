using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Audit 2026-12-02, C7: <c>workspace.grant</c> tells the connection that asked how far the grant has come, stage by stage,
/// and journals the grant pending before its entries and verified after.
/// </summary>
public sealed class GrantProgressTests
{
    [Fact]
    public async Task A_grant_reports_its_progress_to_the_owner_who_asked_and_is_journaled_pending_then_verified()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        for (int file = 0; file < 1200; file++)
        {
            await File.WriteAllTextAsync(Path.Combine(root, $"f{file}.txt"), "x", TestContext.Current.CancellationToken);
        }

        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody granted = await owner.GrantAsync(root);

        WorkspaceGrantProgressBody[] progress = [.. owner.EventsOf<WorkspaceGrantProgressBody>(UiMethods.WorkspaceGrantProgress)];
        Assert.All(progress, report => Assert.Equal(granted.WorkspaceId, report.WorkspaceId));
        Assert.Equal(GrantProgress.Surveying, progress[0].Stage);
        Assert.Contains(progress, static report => string.Equals(report.Stage, GrantProgress.Propagating, StringComparison.Ordinal) && report.Done == 0 && report.Total >= 1200);
        Assert.Contains(progress, static report => string.Equals(report.Stage, GrantProgress.Propagating, StringComparison.Ordinal) && report.Done == report.Total && report.Total >= 1200);
        Assert.Equal([GrantProgress.Verifying, GrantProgress.Finished], progress[^2..].Select(static report => report.Stage), StringComparer.Ordinal);
        WorkspaceGranted[] records = [.. (await bench.EventsAsync()).OfType<WorkspaceGranted>()];
        Assert.Equal([WorkspaceGranted.Pending, WorkspaceGranted.Verified], records.Select(static record => record.Stage), StringComparer.Ordinal);
    }
}
