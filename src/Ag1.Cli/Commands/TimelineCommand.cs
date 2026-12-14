using System.CommandLine;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s session timeline &lt;session&gt;</c> (2026-12-10): a run's timeline (<see cref="Timeline"/>), from the session's journal events
/// (<see cref="SessionEvents"/>). It writes nothing and asks nothing.
/// </summary>
internal static class TimelineCommand
{
    public static Command Create(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id, as 'ag1s session list' shows it." };
        var command = new Command(
            "timeline",
            "Print a session's run in time order: each turn and model request with its time and tokens, retries with their codes, rebases, compactions, repetition-guard blocks and the goal's changes, then the totals. Changes nothing.");
        Option<bool> json = SessionCommands.JsonOption();
        command.Arguments.Add(session);
        command.Options.Add(json);
        command.SetAction((parsed, token) => SessionCommands.WithIdAsync(context, parsed.GetValue(session)!, async (link, id) =>
        {
            IReadOnlyList<JournalEventBody> events = await SessionEvents.ReadAsync(link, id, token).ConfigureAwait(false);
            if (events.Count == 0)
            {
                context.Terminal.WriteError($"ag1s: the journal has no session {id}.");
                return ExitCodes.Failure;
            }

            TimelineBody timeline = Timeline.Of(id, events);
            if (parsed.GetValue(json))
            {
                var document = new Json.JsonDocuments.Timeline(Json.CliJson.Version, timeline.SessionId, timeline.FirstUtc, timeline.LastUtc, timeline.Entries, timeline.Totals);
                Json.CliJson.Write(context.Terminal, document, Json.CliJsonContext.Default.Timeline);
                return ExitCodes.Success;
            }

            context.Terminal.Write(Timeline.Text(timeline));
            return ExitCodes.Success;
        }, token));
        return command;
    }
}
