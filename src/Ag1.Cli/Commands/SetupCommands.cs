using System.CommandLine;
using Ag1.Cli.Setup;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s setup install</c> and <c>ag1s setup uninstall</c> (P8.4 contract 5; plan revision 123,
/// design notes H2).
/// </summary>
internal static class SetupCommands
{
    public static Command Create(CliContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var command = new Command("setup", "Install AG1 Sharp for you from an extracted release, or uninstall it.");
        var install = new Command("install", "Copy this release to your programs folder, add it to your PATH and to the Start menu. Needs no administrator.");
        install.SetAction((_, token) => Run(context) is { } run ? run.InstallAsync(token) : Task.FromResult(ExitCodes.Usage));
        var purge = new Option<bool>("--purge") { Description = "Also delete your data (sessions, journal) and every key the Host keeps." };
        var uninstall = new Command("uninstall", "Revoke every workspace grant, delete the containers and remove the program, the PATH entry, the shortcut and the uninstall entry. Your data is kept unless --purge.");
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        uninstall.Options.Add(purge);
        if (context.Offline)
        {
            uninstall.Options.Add(approveScript);
        }

        uninstall.SetAction((result, token) => Run(context) is { } run
            ? Admin.WithScriptAsync(context, result.GetValue(approveScript), script => run.UninstallAsync(result.GetValue(purge), (all, stop) => UndoHostAsync(context, all, script, stop), token), token)
            : Task.FromResult(ExitCodes.Usage));
        command.Subcommands.Add(install);
        command.Subcommands.Add(uninstall);
        return command;
    }

    /// <summary>
    /// <c>host.uninstall</c>, the Host started if it is not running, asked through the owner's approval as every host-control
    /// request is (plan revision 124, H3); true once the Host undid its share and its process ended. The Host holds the
    /// installation's executables open while it runs, so nothing can be deleted before it has ended (plan revision 130, H9:
    /// found by G15, whose uninstall could not delete <c>ag1s-desktop.exe</c> while the Host was still exiting).
    /// </summary>
    private static async Task<bool> UndoHostAsync(CliContext context, bool purge, Approvals.ApprovalScript? script, CancellationToken cancellationToken) =>
        await Admin.WithHostAsync(context, start: true, async link =>
        {
            HostStatusBody host = await link.CallAsync<EmptyBody, HostStatusBody>(UiMethods.HostStatus, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            HostUninstallResultBody done = await ControlCall.RunAsync<HostUninstallBody, HostUninstallResultBody>(context, link, UiMethods.HostUninstall, new HostUninstallBody(purge), script, cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"The Host revoked {done.Workspaces} workspace grant(s) and {done.Toolchains} toolchain grant(s), deleted {done.Profiles} container profile(s){(purge ? $" and {done.Credentials} key(s)" : string.Empty)}, and stopped.\n");
            if (done.Kept.Count > 0)
            {
                context.Terminal.Write($"Kept {done.Kept.Count} key(s) in Windows Credential Manager: {string.Join("; ", done.Kept)}. Uninstall with --purge to delete them.\n");
            }

            if (!await EndedAsync(host.Pid, cancellationToken).ConfigureAwait(false))
            {
                context.Terminal.WriteError($"The Host (pid {host.Pid}) did not end within {HostExitLimit.TotalSeconds:F0} s; nothing was removed.");
                return ExitCodes.Failure;
            }

            return ExitCodes.Success;
        }, cancellationToken).ConfigureAwait(false) == ExitCodes.Success;

    private static readonly TimeSpan HostExitLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether the Host's process <paramref name="pid"/> has ended within <see cref="HostExitLimit"/>; a Host in this very
    /// process, as a test's is, has nothing to wait for.
    /// </summary>
    private static async Task<bool> EndedAsync(int pid, CancellationToken cancellationToken)
    {
        if (pid == Environment.ProcessId)
        {
            return true;
        }

        System.Diagnostics.Process process;
        try
        {
            process = System.Diagnostics.Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return true;
        }

        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(HostExitLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
    }

    /// <summary>The run on this process's machine; null, with the reason written, when an isolated profile cannot be used.</summary>
    private static SetupRun? Run(CliContext context)
    {
        string? refused = null;
        ISetupMachine? machine = context.Machine ?? WindowsSetupMachine.ForProcess(context.Offline, out refused);
        if (machine is null)
        {
            context.Terminal.WriteError("ag1s: " + refused);
            return null;
        }

        return new SetupRun(machine, context.Terminal, context.BuildId);
    }
}
