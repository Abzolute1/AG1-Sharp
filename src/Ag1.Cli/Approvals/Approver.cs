using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Cli.Approvals;

/// <summary>
/// Answers the Host's questions, an operation's or a host-control action's (design spec §7.10, P3.4 contract 3;
/// revision 19): from the script when there is one, from the person at the console when there is one, and with no
/// otherwise, marked as given with nobody at the terminal (2026-12-11), so the model is not told a user said no. A plan is the
/// exception: with nobody at the terminal it is not answered at all, and waits for the owner. The answer carries the digest of the action that was shown and, to approve, the digest of every field
/// displayed; what is reported is what the Host took. A question that needs Windows Hello (plan revision 92, C36) is shown in
/// full and denied: the console cannot ask Windows Hello, so only the desktop can approve it.
/// </summary>
internal sealed class Approver
{
    private const string Dim = "\x1b[2m";
    private const string Reset = "\x1b[0m";

    private readonly CliContext _context;
    private readonly HostLink _link;
    private readonly ApprovalScript? _script;
    private readonly ApprovalScreen _screen;

    public Approver(CliContext context, HostLink link, ApprovalScript? script)
    {
        _context = context;
        _link = link;
        _script = script;
        _screen = new ApprovalScreen(context.Terminal, context.Time);
    }

    /// <summary>Answers one question; <paramref name="endLine"/> ends a line of output left open before anything is written.</summary>
    /// <param name="view">The question.</param>
    /// <param name="endLine">Ends a line of output left open.</param>
    /// <param name="helloRequired">Whether an Approve needs Windows Hello, which the console cannot ask.</param>
    /// <param name="session">The session the question is of, when it is a session's; named in what a waiting plan says.</param>
    public async Task AnswerAsync(ApprovalView view, Action endLine, bool helloRequired = false, SessionId? session = null)
    {
        ApprovalDecision decision;
        bool unattended = false;
        if (_script is null && !_context.Terminal.IsInteractive && view.Reasons.Contains(AskReason.PlanAcceptance))
        {
            // A plan is accepted or rejected only by the owner (2026-12-11): a client with nobody at it never answers one. It says that the
            // plan waits, for whom and how to answer it, and the turn goes on being followed.
            endLine();
            _context.Terminal.Write(PlanWaits(view, session));
            return;
        }

        if (helloRequired)
        {
            endLine();
            WriteInFull(view);
            _context.Terminal.Write($"{Dim}  This needs Windows Hello as well, which only the desktop can ask, so it is denied here. Such a request can be approved only in the desktop.{Reset}\n");
            decision = ApprovalDecision.Deny;
            unattended = _script is null && !_context.Terminal.IsInteractive;
        }
        else if (_script is not null)
        {
            // A script answers only after every field has been written out in full (revision 19, S-P3-42).
            endLine();
            WriteInFull(view);
            decision = _script.Next();
        }
        else if (_context.Terminal.IsInteractive)
        {
            // The screen makes the affirmative answer possible only once every field has been shown to its end, and
            // a question the Host withdraws while it is shown ends it (revision 19, S-P3-24).
            ApprovalDecision? decided = AskUnlessWithdrawn(view);
            if (decided is null)
            {
                endLine();
                _context.Terminal.Write($"{Dim}  This request was withdrawn: {WhyClosed(_link.ClosedReason(view.ApprovalId))}. Nothing will run.{Reset}\n");
                return;
            }

            decision = decided.Value;
        }
        else
        {
            // Nobody is at this terminal: the action is denied so that the run does not wait, and the Host is told that nobody decided,
            // so the model is not told a user said no (2026-12-11).
            decision = ApprovalDecision.Deny;
            unattended = true;
        }

        // Every field was paged through, details included; the report names those that are not details (plan revision 97, C41).
        IReadOnlyList<Sha256Digest>? displayed = decision == ApprovalDecision.Approve ? ApprovalField.Reported(view.Fields) : null;
        endLine();
        try
        {
            ApprovalAnswerResultBody taken = await _link.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(
                UiMethods.ApprovalAnswer, new ApprovalAnswerBody(view.ApprovalId, view.ActionDigest, decision, displayed, Unattended: unattended ? true : null), CancellationToken.None).ConfigureAwait(false);

            // What is reported is what the Host took, not the key that was pressed.
            string outcome = unattended ? "not run, nobody is at this terminal to approve it" : decision != ApprovalDecision.Approve ? "denied" : taken.Accepted ? "approved" : "not approved: the Host did not take the answer";
            _context.Terminal.Write($"{Dim}  {outcome}: {Sanitizer.Clean(view.Tool)}{Reset}\n");
        }
        catch (HostCallException refused)
        {
            _context.Terminal.WriteError($"ag1s: the answer was not taken: {refused.Message}");
        }
    }

    /// <summary>
    /// What a client with nobody at it says of a plan put to the owner (2026-12-11): that it waits, for whom, and every way to answer it. The
    /// digest's first twelve digits are the ones <c>ag1s plan show</c> writes.
    /// </summary>
    internal static string PlanWaits(ApprovalView view, SessionId? session)
    {
        string id = session?.ToString() ?? "<session>";
        string digest = Convert.ToHexStringLower(view.ActionDigest.ToArray())[..12];
        return $"{Dim}  A plan waits for the owner's answer. Nobody is at this terminal, so it does not answer it; the goal waits, and this terminal goes on following it.{Reset}\n"
            + $"{Dim}  Answer it in the desktop app, or from the owner's terminal: ag1s plan show {id}, then ag1s plan accept {id} {digest} or ag1s plan reject {id} {digest} --reason \"...\".{Reset}\n"
            + $"{Dim}  A goal started with --plan-first --accept-plan-by-rule takes a plan that passes the harness's checks without asking.{Reset}\n";
    }

    private static string WhyClosed(string? reason) => reason switch
    {
        "policyChanged" => "the policy changed",
        "expired" => "it expired",
        "cancelled" => "the turn was cancelled",
        _ => "the Host closed it",
    };

    /// <summary>Shows the screen until the person decides or the Host withdraws the question; null when it withdrew it.</summary>
    private ApprovalDecision? AskUnlessWithdrawn(ApprovalView view)
    {
        using var withdrawn = new CancellationTokenSource();
        void Closed(ApprovalClosedBody closed)
        {
            if (closed.ApprovalId == view.ApprovalId && !string.Equals(closed.Reason, "answered", StringComparison.Ordinal))
            {
                withdrawn.Cancel();
            }
        }

        using IDisposable watching = _link.WatchClosedApprovals(Closed);
        if (_link.ClosedReason(view.ApprovalId) is { } already && !string.Equals(already, "answered", StringComparison.Ordinal))
        {
            withdrawn.Cancel();
        }

        return _screen.Ask(view, withdrawn.Token);
    }

    /// <summary>
    /// Writes every field of an approval out in full before a script answers it (revision 19, S-P3-42): every
    /// character of label and value is shown, a control character as a visible escape, never dropped.
    /// </summary>
    private void WriteInFull(ApprovalView view)
    {
        _context.Terminal.Write($"{Dim}  approval of {string.Concat(FieldText.PlainLines(view.Tool))}, {view.ActionDigest}:{Reset}\n");
        foreach (ApprovalField field in view.Fields)
        {
            IReadOnlyList<string> lines = FieldText.PlainLines(field.Value);
            _context.Terminal.Write($"{Dim}    {string.Concat(FieldText.PlainLines(field.Label))}: {lines[0]}{Reset}\n");
            foreach (string line in lines.Skip(1))
            {
                _context.Terminal.Write($"{Dim}      {line}{Reset}\n");
            }
        }
    }
}
