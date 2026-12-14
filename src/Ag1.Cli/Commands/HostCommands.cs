using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Approvals;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s host start|stop|status|logs</c>, <c>ag1s policy show</c>, <c>ag1s policy mode</c> and <c>ag1s policy egress
/// add|remove</c>. A change of the policy is a host-control action: the Host asks about it on the approval screen
/// before it applies it (revision 19, S-P3-28), and offline <c>--approve-script</c> answers instead.
/// </summary>
internal static class HostCommands
{
    public static Command CreateHost(CliContext context)
    {
        var command = new Command("host", "Start, stop or look at the Host, the background process that does the work.");
        var start = new Command("start", "Start the Host if it is not running.");
        start.SetAction((_, token) => StatusAsync(context, start: true, token));
        var stop = new Command("stop", "Stop the Host. Turns that are running are cancelled.");
        stop.SetAction((_, token) => StopAsync(context, token));
        var status = new Command("status", "Say whether the Host is running.");
        status.SetAction((_, token) => StatusAsync(context, start: false, token));
        command.Subcommands.Add(start);
        command.Subcommands.Add(stop);
        command.Subcommands.Add(status);
        command.Subcommands.Add(HostLogs.Create(context));
        return command;
    }

    public static Command CreatePolicy(CliContext context)
    {
        var command = new Command("policy", "Look at the policy, or change it: the mode, the rules that allow without asking, and the egress list.");
        var show = new Command("show", "Show the policy.");
        show.SetAction((_, token) => ShowPolicyAsync(context, token));
        var egress = new Command("egress", "Change the egress list: the https origins a network tool may reach in a call that nobody approved.");
        egress.Subcommands.Add(WithOrigin(context, "add", "Put an origin on the egress list.", add: true));
        egress.Subcommands.Add(WithOrigin(context, "remove", "Take an origin off the egress list.", add: false));
        command.Subcommands.Add(show);
        command.Subcommands.Add(CreateMode(context));
        command.Subcommands.Add(egress);
        return command;
    }

    /// <summary>Changes the policy's mode, which every session without a mode of its own follows.</summary>
    public static Task<int> ChangeModeAsync(CliContext context, string mode, ApprovalScript? script, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        PolicyBody policy = await ControlCall.RunAsync<PolicySetBody, PolicyBody>(context, link, UiMethods.PolicySet, new PolicySetBody(mode), script, cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"mode      {Admin.ModeName(policy.Mode)}\nrevision  {policy.Revision}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    /// <summary>
    /// Puts an origin on the egress list or takes it off (design spec §7.6, revision 8). The origin is checked
    /// here first, so that a mistyped one is named before the Host is reached.
    /// </summary>
    public static Task<int> ChangeEgressAsync(CliContext context, string origin, bool add, CancellationToken cancellationToken) =>
        ChangeEgressAsync(context, origin, add, script: null, cancellationToken);

    /// <inheritdoc cref="ChangeEgressAsync(CliContext, string, bool, CancellationToken)"/>
    public static Task<int> ChangeEgressAsync(CliContext context, string origin, bool add, ApprovalScript? script, CancellationToken cancellationToken)
    {
        EgressAllowEntry entry;
        try
        {
            entry = EgressAllowEntry.FromOrigin(origin);
        }
        catch (MalformedValueException)
        {
            context.Terminal.WriteError("ag1s: an origin is written https://host or https://*.host, with a public name: for example https://example.com.");
            return Task.FromResult(ExitCodes.Usage);
        }

        PolicyEgressBody body = UiMessages.ToBody(entry);
        PolicySetBody change = add ? new PolicySetBody(AddEgress: [body]) : new PolicySetBody(RemoveEgress: [body]);
        return Admin.WithHostAsync(context, start: true, async link =>
        {
            PolicyBody policy = await ControlCall.RunAsync<PolicySetBody, PolicyBody>(context, link, UiMethods.PolicySet, change, script, cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"{(add ? "added  " : "removed")}  {entry.Origin}\nrevision  {policy.Revision}\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    public static Task<int> StatusAsync(CliContext context, bool start, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start, link =>
    {
        HostStatusBody status = link.Status;
        string head = status.Head.ToString(CultureInfo.InvariantCulture);
        context.Terminal.Write($"running  build {status.BuildId}  pid {status.Pid.ToString(CultureInfo.InvariantCulture)}  epoch {status.Epoch.ToString(CultureInfo.InvariantCulture)}  journal head {head}  sessions {status.Sessions.ToString(CultureInfo.InvariantCulture)}{(status.Offline ? "  offline" : string.Empty)}\n");
        context.Terminal.Write($"this terminal connects as {status.Role}\n");
        context.Terminal.Write($"preview  {(status.PreviewAttached ? "attached" : "unavailable")}\n");
        if (status.Sandboxes is { Detail: { } sandboxes })
        {
            // Windows' room for new sandboxes, while it is short (2026-12-03).
            context.Terminal.Write(Sanitizer.Clean(sandboxes) + "\n");
        }

        return Task.FromResult(ExitCodes.Success);
    }, cancellationToken);

    public static Task<int> StopAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: false, async link =>
    {
        await link.CallAsync<EmptyBody, EmptyBody>(UiMethods.HostStop, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        context.Terminal.Write("stopping\n");
        return ExitCodes.Success;
    }, cancellationToken);

    public static Task<int> ShowPolicyAsync(CliContext context, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        PolicyBody policy = await link.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"mode      {Admin.ModeName(policy.Mode)}\nrevision  {policy.Revision}\n");
        foreach (PolicyRuleBody rule in policy.Rules)
        {
            string when = rule.Predicates.Count == 0 ? "always" : string.Join(" and ", rule.Predicates.Select(static one => $"{one.Argument} {(one.Kind == Domain.Policy.PredicateKind.Prefix ? "starts with" : "is")} '{one.Value}'"));
            context.Terminal.Write($"allow     {rule.Tool} when {when}\n");
        }

        if (policy.Rules.Count == 0)
        {
            context.Terminal.Write("rules     none\n");
        }

        foreach (PolicyEgressBody entry in policy.Egress ?? [])
        {
            context.Terminal.Write($"egress    {Sanitizer.Clean(entry.Scheme)}://{Sanitizer.Clean(entry.Host)}\n");
        }

        if (policy.Egress is null or { Count: 0 })
        {
            context.Terminal.Write("egress    none\n");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    private static Command WithOrigin(CliContext context, string name, string description, bool add)
    {
        var origin = new Argument<string>("origin") { Description = "https://host, or https://*.host for every name under host." };
        Option<string?> approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command(name, description);
        command.Arguments.Add(origin);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => ChangeEgressAsync(context, parsed.GetValue(origin)!, add, script, token), token));
        return command;
    }

    private static Command CreateMode(CliContext context)
    {
        var mode = new Argument<string>("mode") { Description = "standard, full-access or locked-down." };
        mode.AcceptOnlyFromAmong([.. Ag1.Domain.Policy.SessionModes.Names]);
        Option<string?> approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("mode", "Change the default access level, which every session without a level of its own follows.");
        command.Arguments.Add(mode);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => ChangeModeAsync(context, parsed.GetValue(mode)!, script, token), token));
        return command;
    }
}
