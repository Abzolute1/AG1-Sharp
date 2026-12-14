using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Approvals;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s plan show|accept|reject &lt;session&gt;</c> (2026-12-10): the owner answers a plan-first goal's plan from a terminal that does not
/// drive the turn, for example a supervisor that plays the owner of a run nobody watches. Each attends the session as an owner
/// (<c>session.attend</c>), as the desktop's window does, and takes the plan question the Host has open; a plan the model submits while
/// <c>show --wait</c> attends is put to it; <c>show</c> writes every field of it in full with its digest,
/// <c>accept</c> and <c>reject</c> answer it through <c>approval.answer</c>, the desktop's own path, only when its digest begins with the
/// one given, so the answer is for the plan that was read. A rejection may say why: the model is told, and revises the plan. Nothing here
/// answers a plan by itself.
/// </summary>
internal static class PlanCommands
{
    /// <summary>The fewest hexadecimal digits of the digest an answer names.</summary>
    private const int DigestDigits = 6;

    public static Command Create(CliContext context)
    {
        var command = new Command("plan", "Read the plan a plan-first goal put to you, and accept or reject it, from any terminal.");
        var showSession = new Argument<string>("session") { Description = "The session id." };
        var wait = new Option<int>("--wait") { Description = "Seconds to wait for a plan to be put to you; 0 looks once.", DefaultValueFactory = static _ => 0 };
        var show = new Command("show", "Write the plan the session's goal put to you, every step in full, and the digest to answer it with.");
        show.Arguments.Add(showSession);
        show.Options.Add(wait);
        show.SetAction((parsed, token) => RunAsync(context, parsed.GetValue(showSession)!, digest: null, decision: null, reason: null, Math.Max(0, parsed.GetValue(wait)), token));
        command.Subcommands.Add(show);
        command.Subcommands.Add(Answer(context, "accept", "Accept the plan: the goal works it step by step.", ApprovalDecision.Approve));
        command.Subcommands.Add(Answer(context, "reject", "Reject the plan: the goal drafts it again, told what you say with --reason.", ApprovalDecision.Deny));
        command.Subcommands.Add(PlanOfferCommand.Create(context));
        return command;
    }

    private static Command Answer(CliContext context, string name, string description, ApprovalDecision decision)
    {
        var session = new Argument<string>("session") { Description = "The session id." };
        var digest = new Argument<string>("digest") { Description = "The start of the plan's digest, as 'ag1s plan show' wrote it (at least 6 hexadecimal digits)." };
        var reason = new Option<string?>("--reason") { Description = $"What you say of the plan, at most {ApprovalLimits.MaxReason} characters; the model is told." };
        var command = new Command(name, description);
        command.Arguments.Add(session);
        command.Arguments.Add(digest);
        if (decision == ApprovalDecision.Deny)
        {
            command.Options.Add(reason);
        }

        command.SetAction((parsed, token) => RunAsync(context, parsed.GetValue(session)!, parsed.GetValue(digest)!, decision, decision == ApprovalDecision.Deny ? parsed.GetValue(reason) : null, waitSeconds: 0, token));
        return command;
    }

    private static Task<int> RunAsync(CliContext context, string id, string? digest, ApprovalDecision? decision, string? reason, int waitSeconds, CancellationToken cancellationToken)
    {
        if (!SessionId.TryParse(id, out SessionId session))
        {
            context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
            return Task.FromResult(ExitCodes.Usage);
        }

        if (digest is not null && (digest.Length < DigestDigits || !digest.All(Uri.IsHexDigit)))
        {
            context.Terminal.WriteError($"ag1s: give at least {DigestDigits} hexadecimal digits of the plan's digest, as 'ag1s plan show {session}' wrote it.");
            return Task.FromResult(ExitCodes.Usage);
        }

        if (reason is { Length: > ApprovalLimits.MaxReason })
        {
            context.Terminal.WriteError($"ag1s: --reason is at most {ApprovalLimits.MaxReason} characters; this one has {reason.Length}.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            if (!link.IsOwner)
            {
                context.Terminal.WriteError($"ag1s: answering a plan is the owner's, and this terminal connects as {link.Status.Role} because its input or output is redirected. Run it at a console whose input and output are not redirected. Nothing was answered.");
                return ExitCodes.BlockedOnApproval;
            }

            // Attending is what puts the session's plan to this connection and lets it answer; the session itself is not asked anything,
            // since it is busy with the turn the plan waits in.
            await link.CallAsync<SessionRefBody, EmptyBody>(SessionMethods.Attend, new SessionRefBody(session), cancellationToken).ConfigureAwait(false);
            ApprovalView? view = await OpenPlanAsync(link, session, TimeSpan.FromSeconds(Math.Max(waitSeconds, 2)), cancellationToken).ConfigureAwait(false);
            if (view is null)
            {
                context.Terminal.WriteError($"ag1s: session {session} has no plan waiting for an answer. 'ag1s session read {session}' shows what its goal is doing.");
                return ExitCodes.Failure;
            }

            string hex = Convert.ToHexStringLower(view.ActionDigest.ToArray());
            WriteInFull(context, view, hex);
            if (decision is not { } answer)
            {
                context.Terminal.Write($"answer: ag1s plan accept {session} {hex[..12]}  |  ag1s plan reject {session} {hex[..12]} --reason \"...\"\n");
                return ExitCodes.Success;
            }

            if (!hex.StartsWith(digest!.ToLowerInvariant(), StringComparison.Ordinal))
            {
                context.Terminal.WriteError($"ag1s: the plan waiting now has the digest {hex[..12]}, not {digest}: it is not the plan you read. Read it with 'ag1s plan show {session}'. Nothing was answered.");
                return ExitCodes.Failure;
            }

            IReadOnlyList<Sha256Digest>? displayed = answer == ApprovalDecision.Approve ? ApprovalField.Reported(view.Fields) : null;
            ApprovalAnswerResultBody taken = await link.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(
                UiMethods.ApprovalAnswer, new ApprovalAnswerBody(view.ApprovalId, view.ActionDigest, answer, displayed, Reason: reason), cancellationToken).ConfigureAwait(false);
            if (!taken.Accepted)
            {
                context.Terminal.WriteError("ag1s: the Host did not take the answer: the plan was answered, withdrawn or expired meanwhile. 'ag1s plan show' shows what waits now.");
                return ExitCodes.Failure;
            }

            context.Terminal.Write(answer == ApprovalDecision.Approve
                ? $"accepted the plan of {session}: its goal works it step by step\n"
                : $"rejected the plan of {session}{(reason is { Length: > 0 } ? ", with your words" : string.Empty)}: its goal drafts it again\n");
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>The plan question of <paramref name="session"/> the Host shows this attending connection within <paramref name="wait"/>; null with none.</summary>
    private static async Task<ApprovalView?> OpenPlanAsync(HostLink link, SessionId session, TimeSpan wait, CancellationToken cancellationToken)
    {
        using var within = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        within.CancelAfter(wait);
        try
        {
            while (await link.Events.WaitToReadAsync(within.Token).ConfigureAwait(false))
            {
                while (link.Events.TryRead(out Envelope? envelope))
                {
                    if (string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal)
                        && IpcBody.Decode<ApprovalRequestedBody>(envelope.Body) is { } asked
                        && asked.SessionId == session
                        && asked.Reasons.Contains(AskReason.PlanAcceptance)
                        && !IsClosed(link, asked.ApprovalId))
                    {
                        return UiMessages.ReadView(asked);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Nothing was put to the owner in time.
        }

        return null;
    }

    private static bool IsClosed(HostLink link, ApprovalId approval) => link.ClosedReason(approval) is not null;

    /// <summary>Every character of every field, a control character as a visible escape, as the approver writes a question a script answers.</summary>
    private static void WriteInFull(CliContext context, ApprovalView view, string hex)
    {
        context.Terminal.Write(string.Create(CultureInfo.InvariantCulture, $"plan put to you, digest {hex}, {view.Fields.Count} fields, expires {view.ExpiresUtc:u}:\n"));
        foreach (ApprovalField field in view.Fields)
        {
            IReadOnlyList<string> lines = FieldText.PlainLines(field.Value);
            context.Terminal.Write($"  {string.Concat(FieldText.PlainLines(field.Label))}: {lines[0]}\n");
            foreach (string line in lines.Skip(1))
            {
                context.Terminal.Write($"    {line}\n");
            }
        }

        context.Terminal.Write("(end of the plan)\n");
    }
}
