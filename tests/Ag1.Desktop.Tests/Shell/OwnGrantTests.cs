using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The desktop's own folder (plan revision 136, on the owner's instruction of 2026-12-01): in Locked down, where a grant is asked about,
/// the grant New session asks for by itself is approved without being shown, once, and a grant of any other folder is shown as always.
/// In Standard, the default since the access levels of 2026-12-03, opening a folder is the consent and no grant is asked about.
/// </summary>
public sealed class OwnGrantTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_desktops_own_folder_is_granted_without_a_dialog_and_any_other_folder_still_asks()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await LockDownAsync(bench);
        string own = bench.NewDirectory("AG1 Sharp");
        string other = bench.NewDirectory("elsewhere");
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);

        shell.Approvals.ExpectOwnGrant(own);
        await shell.WorkspacesPage!.GrantAsync(own, Ct).WaitAsync(Bound, Ct);

        Assert.Null(shell.Approvals.Current);
        Assert.Equal([own], (await shell.WorkspacesAsync(Ct)).Select(static workspace => workspace.RootPath), StringComparer.Ordinal);

        // The expectation was spent: the next grant, of another folder, is shown and waits for the person.
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Approvals.PropertyChanged += (_, changed) =>
        {
            if (string.Equals(changed.PropertyName, nameof(ApprovalDesk.Current), StringComparison.Ordinal) && shell.Approvals.Current is not null)
            {
                shown.TrySetResult();
            }
        };
        Task asking = shell.WorkspacesPage.GrantAsync(other, Ct);
        await shown.Task.WaitAsync(Bound, Ct);
        await shell.Approvals.DenyAsync(Ct);
        await asking.WaitAsync(Bound, Ct);

        Assert.Equal([own], (await shell.WorkspacesAsync(Ct)).Select(static workspace => workspace.RootPath), StringComparer.Ordinal);
    }

    [Fact]
    public async Task In_standard_any_folder_the_person_opens_is_granted_without_a_dialog()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string other = bench.NewDirectory("elsewhere");
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);

        await shell.WorkspacesPage!.GrantAsync(other, Ct).WaitAsync(Bound, Ct);

        Assert.Null(shell.Approvals.Current);
        Assert.Equal([other], (await shell.WorkspacesAsync(Ct)).Select(static workspace => workspace.RootPath), StringComparer.Ordinal);
    }

    /// <summary>Sets the policy to Locked down through a client of the bench's own, which approves the change.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient setup = (await bench.ConnectAsync()).ApproveEverything();
        await setup.SetModeAsync("locked-down");
    }
}
