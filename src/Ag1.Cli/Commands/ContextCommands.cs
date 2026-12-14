using System.CommandLine;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s context explain --session &lt;id&gt; [--request &lt;n&gt;]</c> (design spec §7.12.7; plan revision 55, E1):
/// reads the session's events (<see cref="SessionEvents"/>: its own stream through <c>session.events</c> for an owner, the journal through
/// <c>journal.read</c>, the method every client has, otherwise) and prints what the context compiler did for the session's requests. It
/// changes nothing and asks nothing. <c>ag1s context instructions [on|off]</c> shows or sets whether sessions load the project's
/// instructions (2026-12-10).
/// </summary>
internal static class ContextCommands
{
    public static Command Create(CliContext context)
    {
        var session = new Option<string>("--session") { Description = "The session id (ses_...).", Required = true };
        var request = new Option<int?>("--request") { Description = "One request of the session, numbered from 1 in the order they were compiled." };
        var explain = new Command("explain", "Show what the context compiler did for each request of a session: its statistics and the reduction ledger.");
        explain.Options.Add(session);
        Option<bool> json = SessionCommands.JsonOption();
        explain.Options.Add(request);
        explain.Options.Add(json);
        explain.SetAction((parsed, token) => ExplainAsync(context, parsed.GetValue(session)!, parsed.GetValue(request), token, parsed.GetValue(json)));
        var command = new Command("context", "Inspect the context a session's requests were compiled from.");
        command.Subcommands.Add(explain);
        command.Subcommands.Add(Instructions(context));
        return command;
    }

    /// <summary>
    /// <c>ag1s context instructions [on|off]</c> (2026-12-10): whether sessions give the model the project's standing instructions, the
    /// <c>AGENTS.md</c> or else <c>CLAUDE.md</c> in their folder's root; with <c>on</c> or <c>off</c>, the owner changes it for every
    /// session from its next turn.
    /// </summary>
    private static Command Instructions(CliContext context)
    {
        var state = new Argument<string?>("state") { Description = "on or off; left out, shows whether sessions load them.", Arity = ArgumentArity.ZeroOrOne };
        state.AcceptOnlyFromAmong("on", "off");
        var command = new Command("instructions", "Show whether sessions give the model the project's AGENTS.md (or else CLAUDE.md), or turn that on or off.");
        command.Arguments.Add(state);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            SessionSettingsBody settings = parsed.GetValue(state) is { } wanted
                ? await link.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Instructions: string.Equals(wanted, "on", StringComparison.Ordinal)), token).ConfigureAwait(false)
                : await link.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), token).ConfigureAwait(false);
            context.Terminal.Write(settings.Instructions == false
                ? "Project instructions are off: sessions do not give the model their folder's AGENTS.md or CLAUDE.md. 'ag1s context instructions on' turns them on from each session's next turn.\n"
                : "Project instructions are on: each turn gives the model the AGENTS.md, or else CLAUDE.md, in the root of its session's folder, as the file is when the turn starts. 'ag1s context instructions off' turns them off.\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    public static Task<int> ExplainAsync(CliContext context, string id, int? request, CancellationToken cancellationToken, bool json = false)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        if (request is < 1)
        {
            context.Terminal.WriteError("ag1s: requests are numbered from 1; give 1 or more.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            IReadOnlyList<JournalEventBody> events = await SessionEvents.ReadAsync(link, session, cancellationToken).ConfigureAwait(false);
            if (events.Count == 0)
            {
                context.Terminal.WriteError($"ag1s: the journal has no event of session {session}. 'ag1s session list' shows the sessions there are.");
                return ExitCodes.Failure;
            }

            int count = ContextExplanation.Requests(events).Count;
            if (request is { } number && number > count)
            {
                context.Terminal.WriteError(string.Create(CultureInfo.InvariantCulture, $"ag1s: session {session} has {count} request{(count == 1 ? string.Empty : "s")}; there is no request {number}."));
                return ExitCodes.Failure;
            }

            if (json)
            {
                Json.CliJson.Write(context.Terminal, ContextExplanation.Document(session, request, events), Json.CliJsonContext.Default.ContextExplain);
                return ExitCodes.Success;
            }

            context.Terminal.Write(request is { } one ? ContextExplanation.One(session, one, events) : ContextExplanation.All(session, events));
            return ExitCodes.Success;
        }, cancellationToken);
    }
}
