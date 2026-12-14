using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s goal cancel &lt;session&gt; [--reason &lt;text&gt;]</c> (plan revision 43, G2): cancels the goal of a session
/// that is still open, from another terminal. <c>ag1s goal review &lt;session&gt; accept|return</c> (plan revision 46,
/// R8): answers the review of a session's goal, on the approval screen or from <c>--approve-script</c>. <c>ag1s goal continue</c>
/// starts the next harness-owned turn of an executing goal after an explicit turn stop. <c>ag1s goal say &lt;session&gt; &lt;text&gt;</c> (2026-12-11)
/// gives the goal the owner's message while the Host carries it on; <c>--say</c> gives one with a resume or a continue. A goal starts with its
/// run: <c>ag1s run --goal</c>.
/// </summary>
internal static class GoalCommands
{
    public static Command Create(CliContext context)
    {
        var command = new Command("goal", "Cancel, pause, resume or continue the goal of an open session, give it a message, or answer its review. A goal starts with 'ag1s run --goal'.");
        var session = new Argument<string>("session") { Description = "The session id." };
        var reason = new Option<string?>("--reason") { Description = "Why it is cancelled." };
        var cancel = new Command("cancel", "Cancel a session's goal: it is abandoned.");
        cancel.Arguments.Add(session);
        cancel.Options.Add(reason);
        cancel.SetAction((parsed, token) => CancelAsync(context, parsed.GetValue(session)!, parsed.GetValue(reason), token));
        command.Subcommands.Add(cancel);
        command.Subcommands.Add(Review(context));
        command.Subcommands.Add(Resume(context));
        command.Subcommands.Add(Continue(context));
        command.Subcommands.Add(Say(context));
        var pausing = new Argument<string>("session") { Description = "The session id." };
        var pause = new Command("pause", "Pause a session's goal: its turn stops now, and nothing continues it until you resume it.");
        pause.Arguments.Add(pausing);
        pause.SetAction((parsed, token) => PauseAsync(context, parsed.GetValue(pausing)!, token));
        command.Subcommands.Add(pause);
        return command;
    }

    /// <summary>
    /// <c>ag1s goal resume &lt;session&gt; [--tokens N] [--hours H] [--tool-calls N] [--requests N] [--no-limit]</c> (row D-P8-115): resumes
    /// a stalled or paused goal, under new limits when any is given (the others kept as they are) or under none, and the Host carries it on.
    /// </summary>
    private static Command Resume(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id." };
        var tokens = new Option<long?>("--tokens") { Description = "A new limit of tokens, counted from the goal's start." };
        var hours = new Option<double?>("--hours") { Description = "A new limit of hours of work, counted from the goal's start." };
        var toolCalls = new Option<int?>("--tool-calls") { Description = "A new limit of tool calls, counted from the goal's start." };
        var requests = new Option<int?>("--requests") { Description = "A new limit of model requests, counted from the goal's start." };
        var noLimit = new Option<bool>("--no-limit") { Description = "Continue without any limit." };
        var approveScript = new Option<string?>("--approve-script") { Description = "Offline: answer the question from this file, one 'approve' or 'deny' per line." };
        var say = SayOption("resumed");
        var command = new Command("resume", "Resume a session's stalled or paused goal: you are shown why it stopped and what it has spent, and asked. A goal paused at a limit needs new limits, or --no-limit.");
        command.Arguments.Add(session);
        foreach (Option option in new Option[] { tokens, hours, toolCalls, requests, noLimit, approveScript, say })
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) => Admin.WithScriptAsync(
            context,
            parsed.GetValue(approveScript),
            script => ResumeAsync(context, parsed.GetValue(session)!, new ResumeLimits(parsed.GetValue(tokens), parsed.GetValue(hours), parsed.GetValue(toolCalls), parsed.GetValue(requests), parsed.GetValue(noLimit)), script, token, parsed.GetValue(say)),
            token));
        return command;
    }

    /// <summary><c>ag1s goal continue &lt;session&gt;</c>: explicitly starts the next harness-owned turn after a stopped executing goal.</summary>
    private static Command Continue(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The executing goal's session id." };
        var say = SayOption("continued");
        var command = new Command("continue", "Continue an executing goal after its prior turn was stopped.");
        command.Arguments.Add(session);
        command.Options.Add(say);
        command.SetAction((parsed, token) => ContinueAsync(context, parsed.GetValue(session)!, token, parsed.GetValue(say)));
        return command;
    }

    /// <summary><c>--say &lt;text&gt;</c> of a resume or a continue (2026-12-11): the owner's message, the first turn of the chain.</summary>
    private static Option<string?> SayOption(string done) =>
        new("--say") { Description = $"A message to the goal, in your words: the first turn of the {done} goal, and the harness carries it on after it." };

    /// <summary>
    /// <c>ag1s goal say &lt;session&gt; &lt;text&gt;</c> (2026-12-11): the owner's message to a goal the Host carries on. It waits until the turn
    /// that carries the message has started; an interrupt (Ctrl+C) before then withdraws it.
    /// </summary>
    private static Command Say(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id of the goal the Host carries on." };
        var text = new Argument<string>("text") { Description = "The message, in your words: it starts the goal's next turn." };
        var command = new Command("say", "Give a goal at work a message: it starts the goal's next turn as your words, and the harness carries it on after it. Waits until that turn has started; Ctrl+C before then withdraws it.");
        command.Arguments.Add(session);
        command.Arguments.Add(text);
        command.SetAction((parsed, token) => SayAsync(context, parsed.GetValue(session)!, parsed.GetValue(text)!, token));
        return command;
    }

    public static Task<int> SayAsync(CliContext context, string id, string text, CancellationToken cancellationToken)
    {
        if (Empty(context, text))
        {
            return Task.FromResult(ExitCodes.Usage);
        }

        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (!link.IsOwner)
            {
                context.Terminal.WriteError(NotOwner("a message to a goal is", link));
                return ExitCodes.BlockedOnApproval;
            }

            context.Terminal.Write($"waiting to give the message to the goal of {session} at the start of its next turn; Ctrl+C withdraws it\n");
            GoalSayResultBody given = await WithdrawableAsync(context, stop => link.CallAsync<GoalSayBody, GoalSayResultBody>(UiMethods.GoalSay, new GoalSayBody(session, text), stop), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"given to the model: turn {given.TurnId} of {session} starts with your message, and the harness carries the goal on after it\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>A call that an interrupt (Ctrl+C) cancels: the Host withdraws the message that waits, and the call ends as stopped.</summary>
    private static async Task<T> WithdrawableAsync<T>(CliContext context, Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using IDisposable interrupt = context.Terminal.OnInterrupt(stop.Cancel);
        try
        {
            return await call(stop.Token).ConfigureAwait(false);
        }
        catch (HostCallException withdrawn) when (stop.IsCancellationRequested)
        {
            context.Terminal.WriteError("ag1s: the message was withdrawn before it was given to the model; nothing of it was sent.");
            throw new OperationCanceledException("The message was withdrawn.", withdrawn, stop.Token);
        }
    }

    /// <summary>Whether a message is empty, said so as 'ag1s session send' says it.</summary>
    private static bool Empty(CliContext context, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            context.Terminal.WriteError("ag1s: the message is empty; there is nothing to send.");
            return true;
        }

        return false;
    }

    /// <summary>The new limits a resume was given on the command line.</summary>
    internal sealed record ResumeLimits(long? Tokens, double? Hours, int? ToolCalls, int? Requests, bool NoLimit)
    {
        /// <summary>Whether any was given.</summary>
        public bool Any => NoLimit || Tokens is not null || Hours is not null || ToolCalls is not null || Requests is not null;

        /// <summary>The limits to send: none with --no-limit, else <paramref name="current"/> with those given in place of its own.</summary>
        public GoalBudgetBody Over(GoalBudgetBody current) => NoLimit ? new GoalBudgetBody() : current with
        {
            Tokens = Tokens ?? current.Tokens,
            WallClockMs = Hours is { } given ? (long)Math.Round(given * 3_600_000d) : current.WallClockMs,
            ToolCalls = ToolCalls ?? current.ToolCalls,
            ModelRequests = Requests ?? current.ModelRequests,
        };

        /// <summary>Why the limits cannot be sent, in words; null when they can.</summary>
        public string? Problem => NoLimit && (Tokens is not null || Hours is not null || ToolCalls is not null || Requests is not null) ? "give --no-limit alone, or the limits you want"
            : Tokens is < 1 || Hours is not null and (<= 0 or > 1_000_000) || ToolCalls is < 1 || Requests is < 1 ? "each new limit is at least 1 (hours above 0)"
            : null;
    }

    public static Task<int> ResumeAsync(CliContext context, string id, ResumeLimits limits, ApprovalScript? script, CancellationToken cancellationToken, string? say = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (say is not null && Empty(context, say))
        {
            return Task.FromResult(ExitCodes.Usage);
        }

        if (!SessionId.TryParse(id, out SessionId session) || limits.Problem is { } problem)
        {
            context.Terminal.WriteError(limits.Problem is { } words ? $"ag1s: {words}." : "ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (!link.IsOwner)
            {
                context.Terminal.WriteError(NotOwner("resuming a goal and changing its limits are", link));
                return ExitCodes.BlockedOnApproval;
            }

            GoalBudgetBody? sent = null;
            if (limits.Any)
            {
                GoalStatusBody status = await link.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session), cancellationToken).ConfigureAwait(false);
                sent = limits.Over(status.Goal?.Limits ?? new GoalBudgetBody());
            }

            GoalResumeResultBody resumed = say is null
                ? await ControlCall.RunAsync<GoalResumeBody, GoalResumeResultBody>(context, link, UiMethods.GoalResume, new GoalResumeBody(session, sent), script, cancellationToken).ConfigureAwait(false)
                : await WithdrawableAsync(context, stop => ControlCall.RunAsync<GoalResumeBody, GoalResumeResultBody>(context, link, UiMethods.GoalResume, new GoalResumeBody(session, sent, say), script, stop), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write(resumed.TurnId is { } turn
                ? $"resumed goal {resumed.GoalId} of {session}: given to the model, turn {turn} starts with your message, and the Host carries the goal on in the background; 'ag1s goal pause {session}' pauses it again\n"
                : $"resumed goal {resumed.GoalId} of {session}: the Host carries it on in the background; 'ag1s goal pause {session}' pauses it again\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    public static Task<int> PauseAsync(CliContext context, string id, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (!link.IsOwner)
            {
                context.Terminal.WriteError(NotOwner("pausing a goal is", link));
                return ExitCodes.BlockedOnApproval;
            }

            GoalResumeResultBody paused = await link.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"paused goal {paused.GoalId} of {session}: nothing continues it until 'ag1s goal resume {session}'\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    public static Task<int> ContinueAsync(CliContext context, string id, CancellationToken cancellationToken, string? say = null)
    {
        if (say is not null && Empty(context, say))
        {
            return Task.FromResult(ExitCodes.Usage);
        }

        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (!link.IsOwner)
            {
                context.Terminal.WriteError(NotOwner("continuing an executing goal is", link));
                return ExitCodes.BlockedOnApproval;
            }

            if (say is { } text)
            {
                GoalSayResultBody given = await WithdrawableAsync(context, stop => link.CallAsync<GoalContinueBody, GoalSayResultBody>(UiMethods.GoalContinue, new GoalContinueBody(session, text), stop), cancellationToken).ConfigureAwait(false);
                context.Terminal.Write($"continuing goal of {session}: given to the model, turn {given.TurnId} starts with your message, and the Host carries the goal on in the background; 'ag1s goal pause {session}' pauses it\n");
                return ExitCodes.Success;
            }

            await link.CallAsync<GoalContinueBody, EmptyBody>(UiMethods.GoalContinue, new GoalContinueBody(session), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"continuing goal of {session}: the Host carries it on in the background; 'ag1s goal pause {session}' pauses it\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>The refusal of a goal command that is the owner's, at a terminal that connects as another role (row D-P8-115).</summary>
    private static string NotOwner(string what, Hosting.HostLink link) =>
        $"ag1s: {what} the owner's, and this terminal connects as {link.Status.Role} because its input or output is redirected. Run it at a console whose input and output are not redirected. Nothing was changed.";

    /// <summary>A command that asks the owner about a session's goal and names the goal it answered for (plan revision 47, B9, B10).</summary>
    public static Command Decision(CliContext context, string name, string description, string method)
    {
        var session = new Argument<string>("session") { Description = "The session id." };
        var approveScript = new Option<string?>("--approve-script") { Description = "Offline: answer the question from this file, one 'approve' or 'deny' per line." };
        var command = new Command(name, description);
        command.Arguments.Add(session);
        command.Options.Add(approveScript);
        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => DecideAsync(context, parsed.GetValue(session)!, method, script, token), token));
        return command;
    }

    public static Task<int> DecideAsync(CliContext context, string id, string method, ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            // Resuming has its own command (row D-P8-115); this one reviews the unresolved reservations.
            BudgetResolveResultBody reviewed = await ControlCall.RunAsync<SessionRefBody, BudgetResolveResultBody>(context, link, method, new SessionRefBody(session), script, cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"reviewed {reviewed.Reviewed} unresolved reservations of goal {reviewed.GoalId}: they stay charged in full\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    private static Command Review(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id." };
        var decision = new Argument<string>("decision") { Description = "accept: the goal is completed; return: it goes back to the work." };
        decision.AcceptOnlyFromAmong(GoalReviewDecisions.Accept, GoalReviewDecisions.Return);
        var approveScript = new Option<string?>("--approve-script") { Description = "Offline: answer the question from this file, one 'approve' or 'deny' per line." };
        var review = new Command("review", "Answer the review of a session's goal: you are shown what the checks found, and asked.");
        review.Arguments.Add(session);
        review.Arguments.Add(decision);
        review.Options.Add(approveScript);
        review.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => ReviewAsync(context, parsed.GetValue(session)!, parsed.GetValue(decision)!, script, token), token));
        return review;
    }

    public static Task<int> ReviewAsync(CliContext context, string id, string decision, ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            GoalReviewResultBody answered = await ControlCall.RunAsync<GoalReviewBody, GoalReviewResultBody>(
                context, link, UiMethods.GoalReview, new GoalReviewBody(session, decision), script, cancellationToken).ConfigureAwait(false);
            context.Terminal.Write(string.Equals(decision, GoalReviewDecisions.Accept, StringComparison.Ordinal)
                ? $"accepted goal {answered.GoalId} of {session}: it is {answered.Phase}\n"
                : $"returned goal {answered.GoalId} of {session} to the work: it is {answered.Phase}, and the session's next turn continues it\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    public static Task<int> CancelAsync(CliContext context, string id, string? reason, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            await link.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(session, reason), cancellationToken).ConfigureAwait(false);
            context.Terminal.Write($"cancelled the goal of {session}\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }
}
