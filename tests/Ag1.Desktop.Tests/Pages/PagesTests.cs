using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Authority;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// The Workspaces page and the policy's mode (plan revision 85, design notes C30) against a real Host: each
/// change only sends its request, the Host asks in the approval desk, and only an answer read whole and approved there changes it.
/// </summary>
public sealed class PagesTests
{
    private const int TestTimeoutMs = 120_000;

    // No xUnit timeout: a timeout abandons the test without disposing its Host, and this test grants real folders, which only the
    // Host's disposal revokes (found by the full run at 8f6d9bb, which left a grant behind). Every wait in it is bounded.
    [Fact]
    public async Task A_folder_is_granted_and_revoked_through_the_dialog_and_a_denied_grant_changes_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();

        // Locked down since the access levels of 2026-12-03: there a grant is asked about in the dialog (Standard grants unasked).
        await using (TestClient setup = (await bench.ConnectAsync()).ApproveEverything())
        {
            await setup.SetModeAsync("locked-down");
        }

        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        WorkspacesViewModel page = ui.Read(() => shell.WorkspacesPage!);
        await page.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal((true, true, true), ui.Read(() => (page.HasNone, page.HasNoToolchains, page.CanChange)));
        Assert.Equal(4, page.Tiers.Count);
        string folder = bench.NewDirectory();
        await page.GrantAsync("   ", TestContext.Current.CancellationToken);
        Assert.Equal((string.Empty, (ApprovalViewModel?)null), ui.Read(() => (page.Note, shell.Approvals.Current)));

        // Denied in the dialog: nothing is granted.
        Task denied = page.GrantAsync(folder, TestContext.Current.CancellationToken);
        ApprovalViewModel asked = await AskedAsync(shell, ui);
        Assert.Equal((ApprovalSubjects.WorkspaceGrant, "Grant a workspace?"), (asked.Request.Subject, asked.Heading));
        Assert.False(ui.Read(() => page.CanChange));
        await shell.Approvals.DenyAsync(TestContext.Current.CancellationToken);
        await denied;
        Assert.StartsWith("Nothing changed: ", ui.Read(() => page.Note), StringComparison.Ordinal);
        Assert.True(ui.Read(() => page.HasNone));

        // Approved after reading: granted, then listed.
        Task granting = page.GrantAsync(folder, TestContext.Current.CancellationToken);
        await ApproveAsync(shell, ui);
        await granting;
        WorkspaceRow row = Assert.Single(ui.Read(() => page.Workspaces.ToArray()));
        Assert.Equal(Path.GetFullPath(folder).TrimEnd('\\'), row.RootPath.TrimEnd('\\'), ignoreCase: true);
        Assert.StartsWith("Granted: ", ui.Read(() => page.Note), StringComparison.Ordinal);

        // Revoked the same way.
        Task revoking = page.RevokeAsync(row, TestContext.Current.CancellationToken);
        await ApproveAsync(shell, ui);
        await revoking;
        Assert.True(ui.Read(() => page.HasNone));
        Assert.StartsWith("Revoked: ", ui.Read(() => page.Note), StringComparison.Ordinal);
    }

    // No xUnit timeout, for the reason above. In Standard, the default since the access levels of 2026-12-03, opening a folder is
    // the consent: it is granted without a dialog; taking it back is still asked.
    [Fact]
    public async Task In_standard_a_folder_is_granted_without_the_dialog_and_revoked_through_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        WorkspacesViewModel page = ui.Read(() => shell.WorkspacesPage!);
        await page.LoadAsync(TestContext.Current.CancellationToken);
        string folder = bench.NewDirectory();

        await page.GrantAsync(folder, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromMilliseconds(TestTimeoutMs), TestContext.Current.CancellationToken);

        Assert.Null(ui.Read(() => shell.Approvals.Current));
        WorkspaceRow row = Assert.Single(ui.Read(() => page.Workspaces.ToArray()));
        Assert.Equal(Path.GetFullPath(folder).TrimEnd('\\'), row.RootPath.TrimEnd('\\'), ignoreCase: true);
        Assert.StartsWith("Granted: ", ui.Read(() => page.Note), StringComparison.Ordinal);

        Task revoking = page.RevokeAsync(row, TestContext.Current.CancellationToken);
        ApprovalViewModel asked = await ApproveAsync(shell, ui);
        await revoking.WaitAsync(TimeSpan.FromMilliseconds(TestTimeoutMs), TestContext.Current.CancellationToken);
        Assert.Equal(ApprovalSubjects.WorkspaceRevoke, asked.Request.Subject);
        Assert.True(ui.Read(() => page.HasNone));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task The_mode_is_read_and_changed_only_through_the_dialog()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        ModeViewModel mode = ui.Read(() => shell.ModePage!);
        await mode.LoadAsync(TestContext.Current.CancellationToken);
        // The Host's default level is Standard since the access levels of 2026-12-03 (Locked down, Standard, Full access; 31ac33ab).
        Assert.Equal("standard", ui.Read(() => mode.Mode));
        Assert.StartsWith("Standard: ", ui.Read(() => mode.ModeWords), StringComparison.Ordinal);

        await mode.SetAsync("standard", TestContext.Current.CancellationToken);
        await mode.SetAsync("eventually", TestContext.Current.CancellationToken);
        Assert.Equal((string.Empty, (ApprovalViewModel?)null), ui.Read(() => (mode.Note, shell.Approvals.Current)));

        Task changing = mode.SetAsync("locked-down", TestContext.Current.CancellationToken);
        ApprovalViewModel asked = await ApproveAsync(shell, ui);
        await changing;
        Assert.Equal(("locked-down", "The mode is now locked-down."), ui.Read(() => (mode.Mode, mode.Note)));
        Assert.Equal(ApprovalSubjects.PolicySet, asked.Request.Subject);
    }

    [Fact]
    public void Each_mode_and_tier_reads_in_words_and_a_folder_shows_its_name()
    {
        Assert.Equal(string.Empty, ModeViewModel.Words("eventually"));
        Assert.StartsWith("Read only: ", ModeViewModel.Words("read-only"), StringComparison.Ordinal);
        Assert.StartsWith("Autonomous: ", ModeViewModel.Words("autonomous"), StringComparison.Ordinal);
        Assert.Equal(
            ("Standard: works freely in this folder and on the web; asks before running with your rights.", "Full access: runs as you and never asks, except posting as you.", "Locked down: asks before every change and command."),
            (ModeViewModel.Words("standard"), ModeViewModel.Words("full-access"), ModeViewModel.Words("locked-down")));
        Assert.Equal(["T1 Read only", "T2 Write", "T3 Web", "T4 Outside containment"], TierLine.All.Select(static tier => tier.Tier), StringComparer.Ordinal);
        Assert.Contains("never a socket of its own", TierLine.All[2].AccessibleName, StringComparison.Ordinal);
        var row = new WorkspaceRow("wsp_1", @"C:\work\notes\");
        Assert.Equal(("notes", "workspaces.revoke.wsp_1"), (row.Name, row.RevokeId));
    }

    private static async Task<ApprovalViewModel> AskedAsync(ShellViewModel shell, InlineUi ui)
    {
        await InlineUi.UntilAsync(shell.Approvals, () => ui.Read(() => shell.Approvals.Current is not null), TestContext.Current.CancellationToken);
        return ui.Read(() => shell.Approvals.Current!);
    }

    private static async Task<ApprovalViewModel> ApproveAsync(ShellViewModel shell, InlineUi ui)
    {
        ApprovalViewModel asked = await AskedAsync(shell, ui);
        ui.Read(() =>
        {
            asked.Viewed(0, 1_000_000, [.. asked.Fields.Select(static field => ((double)field.Index * 10, (double)field.Index * 10 + 5))]);
            return true;
        });
        await shell.Approvals.ApproveAsync(TestContext.Current.CancellationToken);
        return asked;
    }
}
