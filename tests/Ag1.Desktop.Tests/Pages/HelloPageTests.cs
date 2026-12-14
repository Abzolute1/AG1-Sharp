using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Windows Hello in the desktop against a real Host (P6.4 contract 6, AC-6.08's desktop half; plan revision 92,
/// design notes C36), with a fake verifier as the view models are given one. The Settings switch can be
/// turned on only where Windows Hello can be asked; once on, a grant's Approve asks Windows Hello first, sends nothing and
/// keeps the request open when Windows Hello does not confirm it, and is taken when it does; turning it off asks too.
/// </summary>
public sealed class HelloPageTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Windows_Hello_is_turned_on_where_it_can_be_asked_then_guards_a_grant_and_its_own_turning_off()
    {
        await using HostBench bench = await HostBench.StartAsync();

        // Locked down since the access levels of 2026-12-03: there a grant is asked about, so Windows Hello can guard its Approve.
        await using (TestClient setup = (await bench.ConnectAsync()).ApproveEverything())
        {
            await setup.SetModeAsync("locked-down");
        }

        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        var hello = new FakeVerifier();
        shell.Approvals.Verifier = hello;
        ModeViewModel mode = ui.Read(() => shell.ModePage!);
        WorkspacesViewModel workspaces = ui.Read(() => shell.WorkspacesPage!);

        // Not set up on this PC: the switch cannot be turned on, and the page says why.
        ui.Read(() => mode.HelloAvailable = false);
        Assert.False(ui.Read(() => mode.CanChangeHello));
        Assert.StartsWith("Windows Hello is not set up on this PC", ui.Read(() => mode.HelloWords), StringComparison.Ordinal);
        await mode.SetHelloAsync(true, Ct);
        Assert.False(ui.Read(() => mode.HelloRequired));

        // Set up: turned on through the dialog, which does not yet ask Windows Hello.
        ui.Read(() => mode.HelloAvailable = true);
        Task turningOn = mode.SetHelloAsync(true, Ct);
        ApprovalViewModel on = await ReadWholeAsync(shell, ui);
        Assert.False(on.HelloRequired);
        await shell.Approvals.ApproveAsync(Ct);
        await turningOn.WaitAsync(Bound, Ct);
        Assert.Equal((true, "Windows Hello is now asked for."), ui.Read(() => (mode.HelloRequired, mode.Note)));

        // A grant: Windows Hello declines, so nothing is sent and the request stays open; then it confirms.
        Task granting = workspaces.GrantAsync(bench.NewDirectory(), Ct);
        ApprovalViewModel grant = await ReadWholeAsync(shell, ui);
        Assert.Equal((true, "Approve asks for Windows Hello first."), (grant.HelloRequired, grant.HelloHint));
        hello.Next = HelloResult.NotVerified;
        await shell.Approvals.ApproveAsync(Ct);
        Assert.Equal((false, "Windows Hello did not confirm it; nothing was approved. Approve again to retry."), ui.Read(() => (grant.IsSettled, grant.HelloNote)));
        hello.Next = HelloResult.Unavailable;
        await shell.Approvals.ApproveAsync(Ct);
        Assert.StartsWith("Windows Hello cannot be asked on this PC", ui.Read(() => grant.HelloNote), StringComparison.Ordinal);
        Assert.False(granting.IsCompleted);
        hello.Next = HelloResult.Verified;
        await shell.Approvals.ApproveAsync(Ct);
        await granting.WaitAsync(Bound, Ct);
        Assert.StartsWith("Granted: ", ui.Read(() => workspaces.Note), StringComparison.Ordinal);
        Assert.Equal(3, hello.Asked);

        // Turning it off asks Windows Hello too.
        Task turningOff = mode.SetHelloAsync(false, Ct);
        ApprovalViewModel off = await ReadWholeAsync(shell, ui);
        Assert.True(off.HelloRequired);
        await shell.Approvals.ApproveAsync(Ct);
        await turningOff.WaitAsync(Bound, Ct);
        Assert.Equal((false, 4), (ui.Read(() => mode.HelloRequired), hello.Asked));
    }

    /// <summary>The request the dialog shows next, read whole as a person scrolls it.</summary>
    private static async Task<ApprovalViewModel> ReadWholeAsync(ShellViewModel shell, InlineUi ui)
    {
        await InlineUi.UntilAsync(shell.Approvals, () => ui.Read(() => shell.Approvals.Current is { IsSettled: false }), Ct);
        ApprovalViewModel asked = ui.Read(() => shell.Approvals.Current!);
        ui.Read(() =>
        {
            asked.Viewed(0, 1_000_000, [.. asked.Fields.Select(static field => ((double)field.Index * 10, (double)field.Index * 10 + 5))]);
            return true;
        });
        return asked;
    }

    /// <summary>Windows Hello as a test gives it: the answer it is set to, counting how often it was asked.</summary>
    private sealed class FakeVerifier : IHelloVerifier
    {
        public HelloResult Next { get; set; } = HelloResult.Verified;

        public int Asked { get; private set; }

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(Next != HelloResult.Unavailable);

        public Task<HelloResult> VerifyAsync(string message, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(Next);
        }
    }
}
