using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;

namespace Ag1.Kernel.Ultra;

/// <summary>
/// The check of an Ultra turn's finished work items (parallel subagents of 2026-12-03), which the Kernel runs and the model cannot
/// skip: for each item whose builder succeeded, in item order, a fresh checker that saw none of the builder's reasoning reads the
/// item's files and runs its verifiers. It passes an item only with <c>VERDICT: pass</c> and a passing receipt of its own; a failure
/// goes back to a new builder with what the checker found, at most <see cref="MaxAttempts"/> builds in all. Each checker and builder
/// is the parent's own <c>task</c> operation, as a call of the model would be: approved, charged and journaled the same way. The
/// checkers run one at a time: they run the verifiers, which build into the workspace.
/// </summary>
internal sealed class UltraChecks(ExecutionScope scope, OperationExecutor executor, Action<UltraItem, string, string> said)
{
    /// <summary>The most builds of one item: the first, and two after failed checks.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The most of a checker's finding a new builder is given.</summary>
    private const int FindingUnits = 6_000;

    /// <summary>The longest prompt a <c>task</c> takes.</summary>
    private const int PromptUnits = 20_000;

    /// <summary>Checks each item of <paramref name="items"/>, rebuilding what fails, until each is decided or the turn is cancelled.</summary>
    public async Task RunAsync(IReadOnlyList<UltraItem> items, CancellationToken cancellationToken)
    {
        foreach (UltraItem item in items)
        {
            if (scope.Record.FindByKey(item.Key) is not { State: OperationState.Succeeded })
            {
                item.State = UltraItemState.NotBuilt;
                item.Finding = "its builder ended without a result";
                said(item, UltraPhases.Build, $"Item {item.Number} was not built: its builder ended without a result.");
                continue;
            }

            await CheckAsync(item, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CheckAsync(UltraItem item, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (scope.Options.Metered?.Price?.Free != true && scope.Ports.Spend is { } spend && await spend.RefusalAsync(scope.Record.SessionId, cancellationToken).ConfigureAwait(false) is { } spent)
            {
                (item.State, item.Finding) = (UltraItemState.Unverified, "not checked: " + spent);
                said(item, UltraPhases.Verify, $"Item {item.Number} was not checked: {spent}");
                return;
            }

            said(item, UltraPhases.Verify, $"Checking item {item.Number}.");
            OperationRecord check = await RunChildAsync($"ultra-check-{item.Number}-{item.Attempts}", CheckPrompt(item), claims: null, new ChildOrder(SubagentRoles.Verify, item.Number, Checker: true), cancellationToken).ConfigureAwait(false);
            (bool? pass, string finding, string? receipt) = await VerdictAsync(check, cancellationToken).ConfigureAwait(false);
            if (pass == true && receipt is not null)
            {
                (item.State, item.Receipt) = (UltraItemState.Verified, receipt);
                said(item, UltraPhases.Verify, $"Item {item.Number} passed its check.");
                return;
            }

            if (pass is null || (pass == true && receipt is null))
            {
                // A check is evidence only with a verdict and a passing run of the verifiers.
                (item.State, item.Finding) = (UltraItemState.Unverified, pass is null ? "the checker gave no verdict" : "the checker found nothing wrong, but no check of the tests passed");
                said(item, UltraPhases.Verify, $"Item {item.Number} could not be verified: {item.Finding}.");
                return;
            }

            item.Finding = finding;
            if (item.Attempts >= MaxAttempts || cancellationToken.IsCancellationRequested)
            {
                item.State = UltraItemState.Failed;
                said(item, UltraPhases.Verify, $"Item {item.Number} failed its check {item.Attempts} times and is left as it is.");
                return;
            }

            item.Attempts++;
            said(item, UltraPhases.Build, $"Item {item.Number} failed its check; building it again (attempt {item.Attempts} of {MaxAttempts}).");
            OperationRecord rebuilt = await RunChildAsync($"ultra-build-{item.Number}-{item.Attempts}", RebuildPrompt(item, finding), item.Claims, new ChildOrder(SubagentRoles.Build, item.Number), cancellationToken).ConfigureAwait(false);
            if (rebuilt.State != OperationState.Succeeded)
            {
                (item.State, item.Finding) = (UltraItemState.Failed, "its new builder ended without a result after: " + finding);
                said(item, UltraPhases.Build, $"Item {item.Number} could not be built again.");
                return;
            }
        }

        (item.State, item.Finding) = (UltraItemState.Unverified, "the turn was stopped before its check");
    }

    /// <summary>A <c>task</c> the Kernel calls itself, as the parent's own operation; its call id is unique in the turn.</summary>
    private async Task<OperationRecord> RunChildAsync(string callId, string prompt, IReadOnlyList<string>? claims, ChildOrder order, CancellationToken cancellationToken)
    {
        JsonElement arguments = CognitionJson.Build(writer =>
        {
            writer.WriteString("profile", "implement");
            writer.WriteString("prompt", prompt.Length <= PromptUnits ? prompt : prompt[..PromptUnits]);
            if (claims is { Count: > 0 })
            {
                writer.WriteStartArray("claims");
                foreach (string claim in claims)
                {
                    writer.WriteStringValue(claim);
                }

                writer.WriteEndArray();
            }
        });
        var call = new ToolCallBlock(callId, KernelTools.Task, arguments);
        if (!scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out ToolFailure? invalid))
        {
            throw new InvalidOperationException("The Kernel's own task call is not one the catalog takes: " + invalid.Message);
        }

        return await executor.RunAsync(TaskRequests.Request(scope, call, prepared) with { Child = order }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What a checker's run showed: its verdict (null when it gave none or ended without an answer), what it found, and the receipt of
    /// its last verifier run when that run passed.
    /// </summary>
    private async Task<(bool? Pass, string Finding, string? Receipt)> VerdictAsync(OperationRecord check, CancellationToken cancellationToken)
    {
        if (check is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return (null, "the checker ended without an answer", null);
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        string answer = receipt.Data.TryGetProperty("summary", out JsonElement summary) ? summary.GetString() ?? string.Empty : string.Empty;
        string[] lines = answer.Split('\n');
        int first = Array.FindIndex(lines, static line => line.Trim().Length > 0);
        string verdict = first < 0 ? string.Empty : lines[first].Trim();
        bool? pass = verdict.StartsWith("VERDICT:", StringComparison.OrdinalIgnoreCase)
            ? verdict[8..].Trim().ToUpperInvariant() switch
            {
                "PASS" => true,
                "FAIL" => false,
                _ => null,
            }
            : null;
        string finding = string.Join('\n', lines.Skip(first + 1)).Trim();
        finding = finding.Length == 0 ? answer.Trim() : finding;

        // The evidence is the checker's own last verifier run, read from its session, and not what it says of it.
        string? passed = null;
        if (receipt.Data.TryGetProperty("session", out JsonElement session) && SessionId.TryParse(session.GetString(), out SessionId child))
        {
            SessionRecord record = await SessionJournal.LoadAsync(scope.Ports.Reader, child, cancellationToken).ConfigureAwait(false);
            passed = record.Receipts.Count > 0 && record.Receipts[^1].Status == VerificationStatus.Passed ? TypedId.Format(record.Receipts[^1].ReceiptId) : null;
        }

        return (pass, finding.Length <= FindingUnits ? finding : finding[..FindingUnits], passed);
    }


    private static string CheckPrompt(UltraItem item) =>
        "Check one finished work item of a plan. You have not seen how it was done: judge only what is in the workspace now.\n\n"
        + $"The work item {item.Number}, as its builder was asked:\n{item.Prompt}\n\n"
        + $"The files it was to change: {string.Join(", ", item.Claims)}.\n\n"
        + "Read those files and run the checks that apply with check. Decide whether the item is done as asked and the checks pass.\n"
        + "Begin your answer with one line, exactly VERDICT: pass or VERDICT: fail. Then say what you found; for a failure, what is wrong and where.";

    private static string RebuildPrompt(UltraItem item, string finding) =>
        item.Prompt + "\n\nAn independent check of the last attempt at this work item failed. What it found:\n" + finding
        + "\n\nThe last attempt's changes are in the workspace. Fix what the check found.";
}
