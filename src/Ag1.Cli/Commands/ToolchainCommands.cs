using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s toolchain list|detect|grant|revoke</c> (audit 2026-12-02, C4): which compilers, runtimes and package caches the
/// agent's sandbox may use. A grant and a revoke are host-control actions: the Host asks about each on the approval screen,
/// showing exactly which directories every container may then read and run, and offline <c>--approve-script</c> answers instead.
/// </summary>
internal static class ToolchainCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("toolchain", "List, find, grant and revoke the toolchains and package caches the agent's sandbox may use.");
        command.Subcommands.Add(WithDirectory(context, "grant", "Let every container read and run this toolchain directory, or read this package cache.", UiMethods.ToolchainGrant, "granted"));
        command.Subcommands.Add(WithDirectory(context, "revoke", "Take a toolchain grant back.", UiMethods.ToolchainRevoke, "revoked"));
        var list = new Command("list", "List the granted toolchains and package caches.");
        list.SetAction((_, token) => ListAsync(context, token));
        command.Subcommands.Add(list);
        var detect = new Command("detect", "Find the standard toolchain installs and package caches on this machine, and whether each is granted or can be.");
        detect.SetAction((_, token) => DetectAsync(context, token));
        command.Subcommands.Add(detect);
        return command;
    }

    public static Task<int> ListAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        ToolchainListBody listed = await link.CallAsync<EmptyBody, ToolchainListBody>(UiMethods.ToolchainList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Write(context, listed);
        if (listed.Toolchains.Count == 0)
        {
            context.Terminal.WriteError("ag1s: no toolchain is granted. Find the ones on this machine with:  ag1s toolchain detect");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    public static Task<int> DetectAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        ToolchainDetectBody found = await link.CallAsync<EmptyBody, ToolchainDetectBody>(UiMethods.ToolchainDetect, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        foreach (ToolchainCandidateBody candidate in found.Candidates)
        {
            string state = candidate.Granted ? "granted" : candidate.Refusal is null ? "can be granted" : "cannot be granted";
            context.Terminal.Write($"{candidate.Kind,-15} {state,-17} {candidate.Path}\n");
            if (candidate.Refusal is { } refusal)
            {
                context.Terminal.Write($"{string.Empty,-33} {refusal}\n");
            }
        }

        if (found.Candidates.Any(static candidate => !candidate.Granted && candidate.Refusal is null))
        {
            context.Terminal.Write("Grant one with:  ag1s toolchain grant <dir>\n");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    private static Command WithDirectory(CliContext context, string name, string description, string method, string done)
    {
        var directory = new Argument<string>("dir") { Description = "The directory." };
        var approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command(name, description);
        command.Arguments.Add(directory);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => RunAsync(context, method, parsed.GetValue(directory)!, done, script, token), token));
        return command;
    }

    private static Task<int> RunAsync(CliContext context, string method, string directory, string done, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        ToolchainListBody listed = await ControlCall.RunAsync<ToolchainPathBody, ToolchainListBody>(context, link, method, new ToolchainPathBody(full), script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"{done}  {full}\n");
        Write(context, listed);
        return ExitCodes.Success;
    }, cancellationToken);

    private static void Write(CliContext context, ToolchainListBody listed)
    {
        foreach (ToolchainBody toolchain in listed.Toolchains)
        {
            string onPath = toolchain.SearchDirectories.Count == 0 ? "read in place" : "on PATH: " + string.Join("; ", toolchain.SearchDirectories);
            context.Terminal.Write($"{toolchain.Role,-14} {toolchain.Path}  ({onPath}{(toolchain.EntryAdded ? ", access entry added" : string.Empty)})\n");
        }
    }
}
