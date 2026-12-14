using Ag1.Cli.Approvals;
using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Policy;

namespace Ag1.Cli.Commands;

/// <summary>What the commands share: reaching the Host, reporting its errors, and finding a workspace by its directory.</summary>
internal static class Admin
{
    /// <summary>
    /// Connects to the Host, runs <paramref name="work"/> and turns what goes wrong between the two into a
    /// message and an exit code.
    /// </summary>
    public static async Task<int> WithHostAsync(CliContext context, bool start, Func<HostLink, Task<int>> work, CancellationToken cancellationToken)
    {
        try
        {
            HostLink? link = await HostLink.OpenAsync(context, start, cancellationToken).ConfigureAwait(false);
            if (link is null)
            {
                context.Terminal.WriteError(start ? "ag1s: the Host could not be started. 'ag1s host logs' shows why." : "ag1s: the Host is not running. 'ag1s host start' starts it.");
                return ExitCodes.Failure;
            }

            await using (link.ConfigureAwait(false))
            {
                return await work(link).ConfigureAwait(false);
            }
        }
        catch (HostIdentityException impostor)
        {
            // Nothing was sent: not a request, not a secret (audit 2026-12-02, P2).
            context.Terminal.WriteError($"ag1s: {Sanitizer.Clean(impostor.Message)}");
            return ExitCodes.Failure;
        }
        catch (HostStartException failed)
        {
            // What the Host said when it stopped, or where its log is (P4).
            context.Terminal.WriteError($"ag1s: {Sanitizer.Clean(failed.Message)}\nag1s: 'ag1s host logs' shows the end of the Host's log.");
            return ExitCodes.Failure;
        }
        catch (ApprovalBlockedException blocked)
        {
            context.Terminal.WriteError($"ag1s: {blocked.Message}");
            return ExitCodes.BlockedOnApproval;
        }
        catch (HostCallException failed)
        {
            // The Host's words say what went wrong and, where it knows, what to do; its code comes last, for a report (P12).
            string said = Sanitizer.Clean(failed.Message).TrimEnd();
            context.Terminal.WriteError(failed.Code.Length == 0 ? $"ag1s: {said}{NextStep(said, failed.Code)}" : $"ag1s: {said}{NextStep(said, failed.Code)} (error {failed.Code})");
            return ExitCodes.Failure;
        }
        catch (OperationCanceledException)
        {
            context.Terminal.WriteError("ag1s: stopped before it finished. Run the command again to go on.");
            return ExitCodes.Failure;
        }
    }

    /// <summary>
    /// What to do after the Host refused or failed (audit 2026-12-02, P12), unless its words already name a command to run: by the
    /// family of its error code, or after a lost connection.
    /// </summary>
    internal static string NextStep(string said, string code)
    {
        if (said.Contains("'ag1s ", StringComparison.Ordinal) || said.Contains("\"ag1s ", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        string family = code.Split('-') is [_, { } middle, ..] ? middle : string.Empty;
        string step = said.Contains("connection to the Host", StringComparison.OrdinalIgnoreCase) || said.Contains("Host closed", StringComparison.OrdinalIgnoreCase)
            ? "Run the command again; 'ag1s host status' says whether the Host still runs, and 'ag1s host logs' why it stopped."
            : family switch
            {
                "VAL" => "Check what you typed; 'ag1s <command> --help' shows what a command takes.",
                "JRN" => "'ag1s session list' and 'ag1s workspace list' show what there is.",
                "GRT" or "PTH" => "'ag1s workspace list' shows the folders the agent may use; 'ag1s workspace grant <folder>' adds one.",
                "POL" or "AUT" => "'ag1s policy show' shows when the agent may act and when it asks.",
                "PRV" or "VLT" => "'ag1s provider list' shows each provider and whether its key works.",
                "MCP" => "'ag1s mcp list' shows the MCP servers and how each stands.",
                "GOL" => "'ag1s session list' shows the session's state; 'ag1s goal --help' lists what you can do with a goal.",
                _ => "'ag1s host logs' may say more.",
            };
        return (said.EndsWith('.') ? " " : ". ") + step;
    }

    /// <summary>The access level as the command line spells it: <c>standard</c>, <c>full-access</c> or <c>locked-down</c>, or an older mode.</summary>
    public static string ModeName(SessionMode mode) => SessionModes.WireName(mode);

    /// <summary>Reads an offline approval script; null when none was given.</summary>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="FormatException">A line is neither <c>approve</c> nor <c>deny</c>.</exception>
    public static async Task<ApprovalScript?> ReadScriptAsync(string? path, CancellationToken cancellationToken) =>
        path is null ? null : ApprovalScript.Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Runs a host-control command whose offline approval script is at <paramref name="scriptPath"/>: a script that
    /// cannot be read is a usage error, before the Host is reached.
    /// </summary>
    public static async Task<int> WithScriptAsync(CliContext context, string? scriptPath, Func<ApprovalScript?, Task<int>> work, CancellationToken cancellationToken)
    {
        ApprovalScript? script;
        try
        {
            script = await ReadScriptAsync(scriptPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or FormatException)
        {
            context.Terminal.WriteError($"ag1s: {unreadable.Message}");
            return ExitCodes.Usage;
        }

        return await work(script).ConfigureAwait(false);
    }

    /// <summary>
    /// The granted workspace whose root is <paramref name="directory"/>. When there is none and a person is at
    /// the console as an owner (or, offline, a script answers), the Host asks whether to grant it now, on the
    /// approval screen: one question, not two (revision 19, S-P3-28). Otherwise the way to grant it is named.
    /// </summary>
    public static async Task<WorkspaceInfoBody?> FindWorkspaceAsync(CliContext context, HostLink link, string directory, bool offerGrant, ApprovalScript? script, CancellationToken cancellationToken)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        WorkspaceListBody granted = await link.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        if (granted.Workspaces.FirstOrDefault(one => string.Equals(Path.TrimEndingDirectorySeparator(one.RootPath), root, StringComparison.OrdinalIgnoreCase)) is { } found)
        {
            return found;
        }

        if (!offerGrant || !link.IsOwner || (!context.Terminal.IsInteractive && script is null))
        {
            context.Terminal.WriteError($"ag1s: '{root}' is not a granted workspace. Grant it first:  ag1s workspace grant \"{root}\"");
            return null;
        }

        context.Terminal.WriteError($"ag1s: '{root}' is not a workspace yet; opening it. In Locked down the Host asks first.");
        return await ControlCall.RunAsync<WorkspaceGrantBody, WorkspaceInfoBody>(context, link, UiMethods.WorkspaceGrant, new WorkspaceGrantBody(root), script, cancellationToken).ConfigureAwait(false);
    }
}
