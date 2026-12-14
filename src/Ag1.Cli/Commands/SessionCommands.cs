using System.CommandLine;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s session list|read|resume|stop|rename|pin|unpin|archive|restore|delete|close|access</c>: the sessions the Host keeps, the turn one
/// runs, the owner's labels of each (desktop of 2026-12-03), and its access level.
/// </summary>
internal static class SessionCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("session", "List your sessions, stop a turn that runs on, rename, pin, archive or delete a session, or change its access level.");
        var all = new Option<bool>("--all") { Description = "List archived sessions too." };
        var list = new Command("list", "List your sessions, the newest last.");
        Option<bool> json = JsonOption();
        list.Options.Add(all);
        list.Options.Add(json);
        list.SetAction((parsed, token) => ListAsync(context, parsed.GetValue(all), parsed.GetValue(json), token));
        command.Subcommands.Add(list);
        command.Subcommands.Add(WithSession("resume", "Resume a session that was suspended when the Host restarted.", (id, token) => ChangeAsync(context, UiMethods.SessionResume, id, token)));
        command.Subcommands.Add(WithSession("stop", "Stop the turn a session is running, for example one left running with 'ag1s run --detach'.", (id, token) => StopAsync(context, id, token)));
        command.Subcommands.Add(Rename(context));
        command.Subcommands.Add(WithSession("pin", "Pin a session to the top of the list.", (id, token) => LabelAsync(context, SessionMethods.Pin, id, true, token)));
        command.Subcommands.Add(WithSession("unpin", "Unpin a session.", (id, token) => LabelAsync(context, SessionMethods.Pin, id, false, token)));
        command.Subcommands.Add(WithSession("archive", "Archive a session: it leaves the list and stays restorable ('ag1s session list --all' shows it).", (id, token) => LabelAsync(context, SessionMethods.Archive, id, true, token)));
        command.Subcommands.Add(WithSession("restore", "Bring an archived session back to the list.", (id, token) => LabelAsync(context, SessionMethods.Archive, id, false, token)));
        command.Subcommands.Add(WithSession("delete", "Delete a session for good. It is closed and leaves every list; the journal keeps its record.", (id, token) => DeleteAsync(context, id, token)));
        command.Subcommands.Add(WithSession("close", "Close a session: it takes no more prompts, and stays in the list.", (id, token) => ChangeAsync(context, UiMethods.SessionClose, id, token)));
        command.Subcommands.Add(Read(context));
        command.Subcommands.Add(SessionSend.Create(context));
        command.Subcommands.Add(TimelineCommand.Create(context));
        command.Subcommands.Add(Retention(context));
        command.Subcommands.Add(CreateAccess(context));
        return command;
    }

    /// <summary>
    /// <c>ag1s session access &lt;session&gt; &lt;level&gt;</c> (2026-12-03): the session's own access level from its next action;
    /// <c>default</c> follows the default level again. More access than the default is asked about first.
    /// </summary>
    private static Command CreateAccess(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id." };
        var level = new Argument<string>("level") { Description = "standard, full-access, locked-down, or default to follow the default level." };
        level.AcceptOnlyFromAmong([.. Ag1.Domain.Policy.SessionModes.Names, "default"]);
        Option<string?> approveScript = WorkspaceCommands.ApproveScriptOption();
        var command = new Command("access", "Change a session's access level; it counts from the session's next action.");
        command.Arguments.Add(session);
        command.Arguments.Add(level);
        if (context.Offline)
        {
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => SetAccessAsync(context, parsed.GetValue(session)!, parsed.GetValue(level)!, script, token), token));
        return command;
    }

    private static Task<int> SetAccessAsync(CliContext context, string id, string level, Approvals.ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        string? mode = string.Equals(level, "default", StringComparison.Ordinal) ? null : level;
        return Admin.WithHostAsync(context, start: true, async link =>
        {
            SessionInfoBody changed = await ControlCall.RunAsync<SessionModeSetBody, SessionInfoBody>(context, link, AccessMethods.SessionModeSet, new SessionModeSetBody(session, mode), script, cancellationToken, alwaysAsks: false).ConfigureAwait(false);
            context.Terminal.Write($"{changed.SessionId}  {changed.Mode ?? "default level"}\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary><c>ag1s session retention [--keep-days N | --keep-all]</c>: the journal's retention setting and its dry run (audit J6).</summary>
    private static Command Retention(CliContext context)
    {
        var days = new Option<int?>("--keep-days") { Description = "Keep closed sessions this many days after their last use (1 to 36500)." };
        var all = new Option<bool>("--keep-all") { Description = "Keep everything, as by default." };
        var command = new Command("retention", "Show how long closed sessions are kept, and what retention would remove now; nothing is removed.");
        command.Options.Add(days);
        command.Options.Add(all);
        command.SetAction((parsed, token) =>
        {
            int? keep = parsed.GetValue(days);
            bool keepAll = parsed.GetValue(all);
            if (keep is not null && keepAll)
            {
                context.Terminal.WriteError("ag1s: give --keep-days or --keep-all, not both.");
                return Task.FromResult(ExitCodes.Usage);
            }

            var body = new RetentionBody(keep is not null || keepAll ? true : null, keep);
            return Admin.WithHostAsync(context, start: true, async link =>
            {
                RetentionPlanBody plan = await link.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, body, token).ConfigureAwait(false);
                context.Terminal.Write(plan.KeepDays is { } kept ? $"keep      closed sessions {kept} days after their last use\n" : "keep      everything\n");
                foreach (RetentionSessionBody one in plan.WouldGo)
                {
                    string title = one.Title is { Length: > 0 } named ? "  " + Sanitizer.Clean(named).ReplaceLineEndings(" ") : string.Empty;
                    context.Terminal.Write($"would go  {one.SessionId}{title}{(one.Deleted == true ? "  deleted" : string.Empty)}\n");
                }

                context.Terminal.WriteError($"ag1s: {plan.Note}");
                return ExitCodes.Success;
            }, token);
        });
        return command;
    }

    public static Task<int> ListAsync(CliContext context, CancellationToken cancellationToken) => ListAsync(context, all: false, json: false, cancellationToken);

    /// <summary>
    /// One line for each session: its id, its state, its title and what it is doing; pinned ones first. With <paramref name="json"/>
    /// (2026-12-10), the same sessions as one JSON document.
    /// </summary>
    public static Task<int> ListAsync(CliContext context, bool all, bool json, CancellationToken cancellationToken) => Admin.WithHostAsync(context, start: true, async link =>
    {
        SessionListBody sessions = await link.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(all ? true : null, Waiting: true), cancellationToken).ConfigureAwait(false);
        if (json)
        {
            var listed = new List<Json.JsonDocuments.Session>(sessions.Sessions.Count);
            foreach (SessionInfoBody one in sessions.Sessions.OrderByDescending(static one => one.Pinned == true))
            {
                listed.Add(Json.JsonMapping.Session(one, await GoalStates.StallReasonAsync(link, one, cancellationToken).ConfigureAwait(false)));
            }

            Json.CliJson.Write(context.Terminal, new Json.JsonDocuments.SessionList(Json.CliJson.Version, listed), Json.CliJsonContext.Default.SessionList);
            return ExitCodes.Success;
        }

        if (sessions.Sessions.Count == 0)
        {
            context.Terminal.WriteError(all ? "ag1s: there are no sessions yet. 'ag1s' starts a chat in this folder." : "ag1s: there are no sessions to list. 'ag1s' starts a chat in this folder; 'ag1s session list --all' lists archived ones too.");
            return ExitCodes.Success;
        }

        foreach (SessionInfoBody one in sessions.Sessions.OrderByDescending(static one => one.Pinned == true))
        {
            context.Terminal.Write(Line(one, await GoalStates.StallReasonAsync(link, one, cancellationToken).ConfigureAwait(false)) + "\n");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    /// <summary>
    /// A session's summary line, as <c>ag1s session list</c> prints it: its id, state, title, labels, what it is doing, and its goal's state
    /// in words (2026-12-10) with the reason of a stall, given as <paramref name="stallReason"/>.
    /// </summary>
    internal static string Line(SessionInfoBody one, string? stallReason)
    {
        ArgumentNullException.ThrowIfNull(one);
        string title = one.Title is { Length: > 0 } named ? "  " + Sanitizer.Clean(named).ReplaceLineEndings(" ") : "  (no prompt yet)";
        string marks = (one.Pinned == true ? "  pinned" : string.Empty) + (one.Archived == true ? "  archived" : string.Empty) + (one.Tainted ? "  has read outside content" : string.Empty) + (one.Mode is { } level ? "  " + level : string.Empty);
        string goal = GoalStates.Words(one, stallReason) is { } words ? "  goal " + words : string.Empty;
        return $"{one.SessionId}  {one.State,-9}{title}{marks}{RunNote(one.Run)}{WaitNote(one)}{goal}";
    }

    /// <summary>
    /// What of a listed session waits for the owner's answer, as the Host names it (2026-12-11): a plan, an approval, the offer to plan
    /// first or a decision card, with what it is; empty when nothing waits or the Host is older.
    /// </summary>
    internal static string WaitNote(SessionInfoBody one)
    {
        ArgumentNullException.ThrowIfNull(one);
        string what = Sanitizer.Clean(one.WaitingFor ?? string.Empty).ReplaceLineEndings(" ");
        return one.Waiting switch
        {
            SessionWaiting.Plan => $" (a plan to accept or reject: {what}; ag1s plan show {one.SessionId})",
            SessionWaiting.Approval => $" (to run or not: {what})",
            SessionWaiting.PlanOffer => $"  an offer waits for an answer: {what}",
            SessionWaiting.Decision => $"  a decision card waits for an answer: {what}",
            _ => string.Empty,
        };
    }

    /// <summary>
    /// What a listed session is doing right now, when that is more than sitting idle: a turn running, or a question waiting for
    /// an answer. <c>build/Install-Local.ps1</c> waits for these before it closes the installed copy.
    /// </summary>
    public static string RunNote(string? run) => run switch
    {
        SessionRunStates.Running => "  a turn is running",
        SessionRunStates.NeedsApproval => "  a question waits for an answer",
        _ => string.Empty,
    };

    public static Task<int> ChangeAsync(CliContext context, string method, string id, CancellationToken cancellationToken) => WithIdAsync(context, id, (link, session) => ChangeAsync(context, link, method, session, cancellationToken), cancellationToken);

    private static async Task<int> ChangeAsync(CliContext context, Hosting.HostLink link, string method, SessionId session, CancellationToken cancellationToken)
    {
        if (string.Equals(method, UiMethods.SessionClose, StringComparison.Ordinal))
        {
            await link.CallAsync<SessionRefBody, EmptyBody>(method, new SessionRefBody(session), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"closed  {session}\n");
        }
        else
        {
            SessionInfoBody resumed = await link.CallAsync<SessionRefBody, SessionInfoBody>(method, new SessionRefBody(session), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"{resumed.SessionId}  {resumed.State}\n");
        }

        return ExitCodes.Success;
    }

    private static Task<int> StopAsync(CliContext context, string id, CancellationToken cancellationToken) => WithIdAsync(context, id, async (link, session) =>
    {
        TurnStopResultBody stopped = await link.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session), cancellationToken).ConfigureAwait(false);
        if (!stopped.Stopped)
        {
            context.Terminal.WriteError($"ag1s: session {session} is not running a turn; there is nothing to stop. 'ag1s session list' shows what each session is doing.");
            return ExitCodes.Failure;
        }

        context.Terminal.Write($"stopping  {session}\n");
        return ExitCodes.Success;
    }, cancellationToken);

    private static Task<int> LabelAsync(CliContext context, string method, string id, bool on, CancellationToken cancellationToken) => WithIdAsync(context, id, async (link, session) =>
    {
        if (string.Equals(method, SessionMethods.Pin, StringComparison.Ordinal))
        {
            await link.CallAsync<SessionPinBody, EmptyBody>(method, new SessionPinBody(session, on), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"{(on ? "pinned" : "unpinned")}  {session}\n");
        }
        else
        {
            await link.CallAsync<SessionArchiveBody, EmptyBody>(method, new SessionArchiveBody(session, on), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"{(on ? "archived" : "restored")}  {session}\n");
        }

        return ExitCodes.Success;
    }, cancellationToken);

    private static Task<int> DeleteAsync(CliContext context, string id, CancellationToken cancellationToken) => WithIdAsync(context, id, async (link, session) =>
    {
        SessionDeleteResultBody deleted = await link.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(session), cancellationToken).ConfigureAwait(false);
        context.Terminal.Write($"deleted  {session}\n");
        context.Terminal.WriteError($"ag1s: {deleted.Note}");
        return ExitCodes.Success;
    }, cancellationToken);

    private static Command Rename(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id, as 'ag1s session list' shows it." };
        var title = new Argument<string>("title") { Description = "Its new title, at most 80 characters. \"\" goes back to the title its first prompt gives it." };
        var command = new Command("rename", "Give a session a title of your own.");
        command.Arguments.Add(session);
        command.Arguments.Add(title);
        command.SetAction((parsed, token) => WithIdAsync(context, parsed.GetValue(session)!, async (link, id) =>
        {
            await link.CallAsync<SessionRenameBody, EmptyBody>(SessionMethods.Rename, new SessionRenameBody(id, parsed.GetValue(title) ?? string.Empty), token).ConfigureAwait(false);
            context.Terminal.Write($"renamed  {id}\n");
            return ExitCodes.Success;
        }, token));
        return command;
    }

    /// <summary><c>ag1s session read</c>: <see cref="SessionRead"/>.</summary>
    private static Command Read(CliContext context) => SessionRead.Create(context);

    /// <summary>One turn as <c>ag1s session read</c> prints it, without results.</summary>
    internal static string Transcript(ConversationTurnBody turn) => SessionRead.Transcript(turn, null);

    /// <summary>Runs <paramref name="work"/> on the session <paramref name="id"/> names; a malformed id is a usage error before the Host is reached.</summary>
    internal static Task<int> WithIdAsync(CliContext context, string id, Func<Hosting.HostLink, SessionId, Task<int>> work, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id. 'ag1s session list' shows them; each starts with ses_.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, link => work(link, session), cancellationToken);
    }

    /// <summary>The <c>--json</c> option of a command that reads (2026-12-10): one JSON document on stdout instead of the text.</summary>
    internal static Option<bool> JsonOption() => new("--json") { Description = "Print one JSON document, on one line, instead of the text (the fields are listed in the user guide)." };

    private static Command WithSession(string name, string description, Func<string, CancellationToken, Task<int>> run)
    {
        var session = new Argument<string>("session") { Description = "The session id, as 'ag1s session list' shows it." };
        var command = new Command(name, description);
        command.Arguments.Add(session);
        command.SetAction((parsed, token) => run(parsed.GetValue(session)!, token));
        return command;
    }
}
