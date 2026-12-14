using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s workspace grant|revoke|list</c>: which directories the agent's sandbox may work in. A grant and a revoke
/// are host-control actions: the Host asks about each on the approval screen before it applies it (revision 19,
/// S-P3-28), and offline <c>--approve-script</c> answers instead.
/// </summary>
internal static class WorkspaceCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("workspace", "Grant, revoke and list the directories the agent may work in.");
        command.Subcommands.Add(WithDirectory(context, "grant", "Let the agent's sandbox read and change this directory.", (directory, script, token) => GrantAsync(context, directory, script, token)));
        command.Subcommands.Add(WithDirectory(context, "revoke", "Take the grant of this directory back and restore its access control.", (directory, script, token) => RevokeAsync(context, directory, script, token)));
        var list = new Command("list", "List the granted workspaces.");
        list.SetAction((_, token) => ListAsync(context, token));
        command.Subcommands.Add(list);
        return command;
    }

    public static Task<int> GrantAsync(CliContext context, string directory, CancellationToken cancellationToken) =>
        GrantAsync(context, directory, script: null, cancellationToken);

    public static Task<int> GrantAsync(CliContext context, string directory, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        WorkspaceInfoBody granted = await ControlCall.RunAsync<WorkspaceGrantBody, WorkspaceInfoBody>(
            context, link, UiMethods.WorkspaceGrant, new WorkspaceGrantBody(Path.GetFullPath(directory)), script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"granted  {granted.WorkspaceId}  {granted.RootPath}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    public static Task<int> RevokeAsync(CliContext context, string directory, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        if (await Admin.FindWorkspaceAsync(context, link, directory, offerGrant: false, script: null, cancellationToken).ConfigureAwait(false) is not { } workspace)
        {
            return ExitCodes.Failure;
        }

        await ControlCall.RunAsync<WorkspaceRefBody, EmptyBody>(context, link, UiMethods.WorkspaceRevoke, new WorkspaceRefBody(workspace.WorkspaceId), script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"revoked  {workspace.WorkspaceId}  {workspace.RootPath}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    public static Task<int> ListAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        WorkspaceListBody granted = await link.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        foreach (WorkspaceInfoBody one in granted.Workspaces)
        {
            context.Terminal.Write($"{one.WorkspaceId}  {one.RootPath}\n");
        }

        if (granted.Workspaces.Count == 0)
        {
            context.Terminal.WriteError("ag1s: no workspace is granted. Grant one with:  ag1s workspace grant <dir>");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    private static Command WithDirectory(CliContext context, string name, string description, Func<string, ApprovalScript?, CancellationToken, Task<int>> run)
    {
        var directory = new Argument<string>("dir") { Description = "The directory." };
        var approveScript = ApproveScriptOption();
        var command = new Command(name, description);
        command.Arguments.Add(directory);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => run(parsed.GetValue(directory)!, script, token), token));
        return command;
    }

    /// <summary>Offline only: the answers to the Host's questions, one <c>approve</c> or <c>deny</c> per line.</summary>
    public static Option<string?> ApproveScriptOption() =>
        new("--approve-script") { Description = "Offline: answer the Host's question from this file, one 'approve' or 'deny' per line." };
}
