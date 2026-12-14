using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s undo &lt;opn_id&gt;</c> (design spec P4.4 contract 18; plan revision 50, U7): undoes one write or edit. The
/// Host finds its session, shows the owner the change, and asks; the offline script answers that question, and the
/// restore's own write question when the session's mode asks one.
/// </summary>
internal static class UndoCommand
{
    public static Command Create(CliContext context)
    {
        var operation = new Argument<string>("operation") { Description = "The id of the write or edit to undo (opn_...), as the session's journal names it." };
        var approveScript = new Option<string?>("--approve-script") { Description = "Offline: answer the questions from this file, one 'approve' or 'deny' per line." };
        var command = new Command("undo", "Undo one write or edit: the file gets back its content from before the change, if it is still as the change left it. You are shown the change and asked.");
        command.Arguments.Add(operation);
        command.Options.Add(approveScript);
        command.SetAction((parsed, token) => Admin.WithScriptAsync(context, parsed.GetValue(approveScript), script => RunAsync(context, parsed.GetValue(operation)!, script, token), token));
        return command;
    }

    public static Task<int> RunAsync(CliContext context, string id, ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (!OperationId.TryParse(id, out OperationId operation))
        {
            context.Terminal.WriteError("ag1s: that is not an operation id; an operation id starts with opn_.");
            return Task.FromResult(ExitCodes.Usage);
        }

        return Admin.WithHostAsync(context, start: true, async link =>
        {
            OpUndoResultBody undone = await ControlCall.RunAsync<OpUndoBody, OpUndoResultBody>(context, link, UiMethods.OpUndo, new OpUndoBody(operation), script, cancellationToken, operations: true).ConfigureAwait(false);
            if (string.Equals(undone.Outcome, "completed", StringComparison.Ordinal))
            {
                context.Terminal.Write($"undid {operation} of {undone.SessionId}: the file is as it was before the change\n");
                return ExitCodes.Success;
            }

            context.Terminal.WriteError($"ag1s: did not undo {operation} of {undone.SessionId}: {undone.Reason}; nothing was written, and the change cannot be undone again.");
            return ExitCodes.Failure;
        }, cancellationToken);
    }
}
