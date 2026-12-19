using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The checks of an accepted plan's steps as the model runs them (2026-12-10): a <c>shell</c> command that is a standing step's check,
/// as the plan gives it, is recorded as <c>plan.step_checked</c> once it ends, passed when it exits 0 and its output contains the text the
/// step expects, with the digest of each file the step produces at that moment. A step's item is done only on such a pass
/// (<see cref="StepGate"/>). Nothing else changes: the command ran as any command does, and its result is the model's as before.
/// </summary>
internal static class StepChecks
{
    /// <summary>What the journal calls the digests of a checked step's products.</summary>
    public const string Kind = "plan.products";

    /// <summary>Records the steps whose check the shell call <paramref name="call"/>, run as <paramref name="ran"/>, was; nothing for another call.</summary>
    public static async Task AfterAsync(ExecutionScope scope, OperationExecutor executor, ToolCallBlock call, OperationRecord ran, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(ran);
        if (!string.Equals(ran.Kind, "shell", StringComparison.Ordinal)
            || ran.State is not (OperationState.Succeeded or OperationState.Failed)
            || !ShownTools.Follows(scope.Record)
            || scope.Record.ActiveGoal is not { Plan.AcceptedId: { } planId } goal
            || PlanProgress.Of(goal, scope.Record.Cognition) is not { } progress
            || !call.Arguments.TryGetProperty("command", out JsonElement given) || given.GetString() is not { } command)
        {
            return;
        }

        // A run is recorded for the steps it checks that are not done (2026-12-12): the gate reads a step's record only when its item is closed,
        // so a done step's record is read by nothing; every run of a check sixteen steps shared was recorded sixteen times, 256 in twelve minutes.
        PlanStep[] steps = [.. progress.Order.Where(step => step.Cancelled is null && !progress.IsDone(step.Id) && step.Check is { } check && Same(check, command))];
        if (steps.Length == 0)
        {
            return;
        }

        (int? exit, string output) = await OutcomeAsync(scope, ran, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, string?> digests = await FileDigests.RunAsync(scope, executor, Kind, call.Id + ":products", steps.SelectMany(static step => step.Produces), cancellationToken).ConfigureAwait(false)
            ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        await scope.Journal.AppendAsync([.. steps.Select(step => (EventPayload)new PlanStepChecked(
            goal.Id,
            planId,
            step.Id,
            ran.Id,
            exit == 0 && (step.Expect is null || output.Contains(step.Expect, StringComparison.Ordinal)),
            [.. step.Produces.Select(path => new StepProduct(path, Digest(digests, path)))]))]).ConfigureAwait(false);
    }

    /// <summary>How a step's check must be run to count, as every line that asks for it says.</summary>
    public const string WholeCommand = "with shell as the whole command, not as part of a longer one";

    /// <summary>
    /// What the step lines say of the <c>check</c> tool (2026-12-11). A check of kind test runs the pinned verifier's own command
    /// (Node's is <c>npm.cmd test --silent</c> through cmd, not the plan's <c>npm test</c> through the shell), is judged by its verifier's
    /// rules and not by the step's expected text, and records a verification receipt, not a step's check; so it does not count for a step.
    /// </summary>
    public const string CheckToolDoesNotCount = "a check tool call does not count for a step";

    /// <summary>Whether <paramref name="command"/> is <paramref name="check"/>, the space around and within them aside.</summary>
    public static bool Same(string check, string command) => string.Equals(Normal(check), Normal(command), StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="command"/> holds <paramref name="check"/> as a part of it and is not it (2026-12-11): piped, redirected, or
    /// with something before or after. The check stands on its own words: <c>npm test</c> is not within <c>pnpm test</c> or <c>npm tests</c>.
    /// </summary>
    public static bool Within(string check, string command)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(command);
        string wanted = Normal(check);
        string given = Normal(command);
        if (wanted.Length == 0 || string.Equals(wanted, given, StringComparison.Ordinal))
        {
            return false;
        }

        for (int at = given.IndexOf(wanted, StringComparison.Ordinal); at >= 0; at = given.IndexOf(wanted, at + 1, StringComparison.Ordinal))
        {
            int end = at + wanted.Length;
            if ((at == 0 || !Word(given[at - 1]) || !Word(wanted[0])) && (end == given.Length || !Word(given[end]) || !Word(wanted[^1])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The line a <c>shell</c> call's result is given when <paramref name="command"/> holds the check of a standing step that is not done,
    /// and is not that check (2026-12-11): it did not count for the step, and how to run it so it does. Empty for any other command.
    /// A model ran <c>npm test 2&gt;&amp;1 | Select-Object -Last 3</c> to clear a refusal, was refused again with the same words, and the goal
    /// stalled; the result of the run is where it learns that the run did not count.
    /// </summary>
    public static string Note(SessionRecord record, string command)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(command);
        if (!ShownTools.Follows(record) || record.ActiveGoal is not { } goal || PlanProgress.Of(goal, record.Cognition) is not { } progress)
        {
            return string.Empty;
        }

        var lines = new System.Text.StringBuilder();
        foreach (IGrouping<string, PlanStep> same in progress.Order
            .Where(step => step.Cancelled is null && !progress.IsDone(step.Id) && step.Check is { } check && Within(check, command))
            .GroupBy(static step => Normal(step.Check!), StringComparer.Ordinal))
        {
            string check = same.First().Check!.ReplaceLineEndings(" ");
            string steps = string.Join(", ", same.Select(static step => step.Id));
            lines.Append($"note: this command holds `{check}`, the check of {steps}, as a part of a longer command, so it did not count as {(same.Count() == 1 ? "that step's" : "those steps'")} check. Run `{check}` {WholeCommand}; a step is done once its check passes so.\n");
        }

        return lines.ToString();
    }

    /// <summary>A character a command's word is made of: the check's first and last words end where one of these does not follow.</summary>
    private static bool Word(char one) => char.IsLetterOrDigit(one) || one is '_' or '-' or '.' or '/' or '\\' or ':' or '@' or '=';

    /// <summary>The digest of <paramref name="path"/> among <paramref name="digests"/>, whichever way its separators are written; null when it has no file.</summary>
    public static string? Digest(IReadOnlyDictionary<string, string?> digests, string path)
    {
        ArgumentNullException.ThrowIfNull(digests);
        ArgumentNullException.ThrowIfNull(path);
        return digests.TryGetValue(path, out string? found)
            ? found
            : digests.FirstOrDefault(pair => string.Equals(pair.Key.Replace('\\', '/'), path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).Value;
    }

    private static string Normal(string command) => string.Join(' ', command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The command's exit code, none when it did not end by itself, and its output.</summary>
    private static async Task<(int? Exit, string Output)> OutcomeAsync(ExecutionScope scope, OperationRecord ran, CancellationToken cancellationToken)
    {
        if (ran.ResultDigest is not { } digest)
        {
            return (null, string.Empty);
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        int? exit = receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("exitCode", out JsonElement code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int value) ? value : null;
        string output = await ReceiptStore.ReadStreamTextAsync(scope.Ports.Blobs, receipt, ToolStreams.Output, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        return (ran.State == OperationState.Succeeded ? exit : null, output);
    }
}
