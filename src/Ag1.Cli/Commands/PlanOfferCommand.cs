using System.CommandLine;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s plan offer [on|off]</c> (2026-12-11): whether the owner's start of a large goal that is not plan first is answered with the
/// harness's offer to plan it first, a decision card with "Plan first" and "Start now"; with <c>on</c> or <c>off</c>, the owner changes it
/// for the next goal started in any session. The card is answered as any: <c>ag1s session send &lt;session&gt; --prompt "Plan first"</c>.
/// </summary>
internal static class PlanOfferCommand
{
    public static Command Create(CliContext context)
    {
        var state = new Argument<string?>("state") { Description = "on or off; left out, shows whether the offer is made.", Arity = ArgumentArity.ZeroOrOne };
        state.AcceptOnlyFromAmong("on", "off");
        var command = new Command("offer", "Show whether a large goal started without --plan-first is first offered plan mode, or turn that on or off.");
        command.Arguments.Add(state);
        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            SessionSettingsBody settings = parsed.GetValue(state) is { } wanted
                ? await link.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(PlanOffer: string.Equals(wanted, "on", StringComparison.Ordinal)), token).ConfigureAwait(false)
                : await link.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), token).ConfigureAwait(false);
            context.Terminal.Write(settings.PlanOffer == false
                ? "The plan offer is off: a goal starts as it is given. 'ag1s plan offer on' turns it on.\n"
                : "The plan offer is on: a large goal started without --plan-first (400 lines of specification files, or 8 criteria and requirements) is first offered as a card, \"Plan first\" or \"Start now\", answered with 'ag1s session send <session> --prompt \"Plan first\"'. 'ag1s plan offer off' turns it off.\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }
}
