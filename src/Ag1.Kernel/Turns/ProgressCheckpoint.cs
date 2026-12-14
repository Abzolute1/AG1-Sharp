using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// A request-local reminder for an executing goal that has kept observing without changing the workspace. It is guidance,
/// never a refusal or a budget: the model may still investigate when that is the concrete next action. It does not make
/// claims about external capability availability: a tool result may be scoped to one command, containment tier, package,
/// endpoint, or transient condition.
/// </summary>
internal sealed class ProgressCheckpoint
{
    /// <summary>Enough observations to map a small integration without nagging after an ordinary search-and-read exchange.</summary>
    public const int AfterObservations = 8;

    /// <summary>Several time limits in one turn are enough evidence to change approach rather than keep probing the same capability.</summary>
    public const int AfterTimeouts = 3;

    /// <summary>
    /// Two failed implementation or verification commands are enough to ask for a focused repair before the model repeats
    /// the same broad approach. This remains guidance: a model may investigate when the receipt identifies a new layer.
    /// </summary>
    public const int AfterRepairFailures = 2;

    private readonly HashSet<OperationId> _before = [];
    private readonly Goals.ReadCoverage _coverage = new();
    private readonly HashSet<OperationId> _counted = [];
    private int _observations;
    private int _timeouts;
    private int _repairFailures;
    private bool _timeoutCheckpointShown;
    private bool _failureScopeCheckpointShown;
    private bool _repairCheckpointShown;

    /// <summary>Begins a new turn, excluding setup operations such as a goal's baseline detection.</summary>
    public Task StartAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        _ = blobs;
        _ = cancellationToken;
        _before.Clear();
        _counted.Clear();
        _observations = 0;
        _timeouts = 0;
        _repairFailures = 0;
        _timeoutCheckpointShown = false;
        _failureScopeCheckpointShown = false;
        _repairCheckpointShown = false;
        foreach (OperationRecord operation in record.Operations)
        {
            _before.Add(operation.Id);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Accounts for newly settled operations and returns one compact execution reminder once the turn has sustained
    /// observation without a successful workspace change. A failed shell command is not progress merely because it ran
    /// in a writable tier: its receipt must say it exited zero before it clears the observation streak.
    /// </summary>
    public async Task<string?> LineAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (record.ActiveGoal is not { Phase: GoalPhase.Executing or GoalPhase.Verifying })
        {
            return null;
        }

        foreach (OperationRecord operation in record.Operations)
        {
            if (_before.Contains(operation.Id) || !_counted.Add(operation.Id) || !Terminal(operation.State) || !CountsAsModelStep(operation))
            {
                continue;
            }

            if (TimedOut(operation))
            {
                _timeouts++;
            }

            if (await RepairFailureAsync(operation, blobs, cancellationToken).ConfigureAwait(false))
            {
                _repairFailures++;
            }
            else if (await SuccessfulShellAsync(operation, blobs, cancellationToken).ConfigureAwait(false))
            {
                // A successful command is evidence that the attempted repair or verification advanced. It need not have
                // edited a file (for example, a check can pass), so keep this separate from the observation counter.
                _repairFailures = 0;
            }

            if (await ChangedWorkspaceAsync(operation, blobs, cancellationToken).ConfigureAwait(false))
            {
                _observations = 0;
                _repairFailures = 0;
            }
            else if (!await _coverage.TaughtAsync(record, blobs, operation, cancellationToken).ConfigureAwait(false))
            {
                // A read of lines the goal had not read taught something new, so it is not counted: reading a long file once is never
                // looping (2026-12-10). Everything else that changed nothing counts as it always did.
                _observations++;
            }
        }

        if (!_timeoutCheckpointShown && _timeouts >= AfterTimeouts)
        {
            _timeoutCheckpointShown = true;
            return $"{_timeouts} tool calls have reached their time limits in this turn. A timeout does not identify its cause; do not spend another call merely probing the same capability. Use the evidence already available to choose a workaround, test a different layer, or state one specific blocker.";
        }

        if (!_failureScopeCheckpointShown && _repairFailures > 0)
        {
            _failureScopeCheckpointShown = true;
            return "A tool call failed. Its receipt establishes only the exact command, target and containment tier that failed; it does not establish that a broader capability, package source or toolchain is unavailable. Before declaring a blocker or replacing a required dependency, inspect that receipt and take one narrow action that distinguishes the likely cause.";
        }

        if (!_repairCheckpointShown && _repairFailures >= AfterRepairFailures)
        {
            _repairCheckpointShown = true;
            return $"REPAIR MODE: {_repairFailures} implementation or verification commands have failed in this turn without a successful command or workspace change. Before another retry, use the recorded error and the relevant source to choose one smallest repair, make that repair, then rerun the same check. Do not restart a broad inventory, swap toolchains, or regenerate unrelated files unless the receipt shows that is necessary.";
        }

        return _observations < AfterObservations
            ? null
            : $"{_observations} observation calls have settled this turn without a workspace change. Choose one concrete next step now: make the smallest change justified by evidence already read, run a verifier after a change, or state one specific external blocker. Do not repeat a broad inventory or re-map contracts already inspected.";
    }

    /// <summary>
    /// A non-zero shell result is a repair signal only when it is not a timeout. An explicit access-denied result is also
    /// a repair signal when a compound shell command masked its failing subcommand with a final successful command.
    /// </summary>
    private static async Task<bool> RepairFailureAsync(OperationRecord operation, IBlobStore blobs, CancellationToken cancellationToken)
    {
        // A tool that records a stable failure (for example an unavailable compiler, a denied write, or a failed
        // verifier) is already a failed repair step even when it has no shell-style exit code.
        if (operation.State == OperationState.Failed && !TimedOut(operation))
        {
            return true;
        }

        int? exitCode = await ShellExitCodeAsync(operation, blobs, cancellationToken).ConfigureAwait(false);
        return exitCode is { } code && code != 0 && !TimedOut(operation)
            || await ShellAccessDeniedAsync(operation, blobs, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> SuccessfulShellAsync(OperationRecord operation, IBlobStore blobs, CancellationToken cancellationToken) =>
        await ShellExitCodeAsync(operation, blobs, cancellationToken).ConfigureAwait(false) == 0
        && !await ShellAccessDeniedAsync(operation, blobs, cancellationToken).ConfigureAwait(false);

    private static async Task<int?> ShellExitCodeAsync(OperationRecord operation, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (!string.Equals(operation.Kind, "shell", StringComparison.Ordinal) || operation.ResultDigest is not { } digest)
        {
            return null;
        }

        try
        {
            var receipt = await ReceiptStore.LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
            return receipt.Data.ValueKind == JsonValueKind.Object
                && receipt.Data.TryGetProperty("exitCode", out JsonElement exitCode)
                && exitCode.ValueKind == JsonValueKind.Number
                && exitCode.TryGetInt32(out int code)
                ? code
                : null;
        }
        catch (Exception failed) when (failed is JsonException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<bool> ShellAccessDeniedAsync(OperationRecord operation, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (!string.Equals(operation.Kind, "shell", StringComparison.Ordinal) || operation.ResultDigest is not { } digest)
        {
            return false;
        }

        try
        {
            var receipt = await ReceiptStore.LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
            return receipt.Data.ValueKind == JsonValueKind.Object
                && receipt.Data.TryGetProperty("tail", out JsonElement tail)
                && tail.ValueKind == JsonValueKind.String
                && AccessDeniedText(tail.GetString());
        }
        catch (Exception failed) when (failed is JsonException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool AccessDeniedText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.ToLowerInvariant();
        return value.Contains("access is denied", StringComparison.Ordinal)
            || value.Contains("access denied", StringComparison.Ordinal)
            || value.Contains("permission denied", StringComparison.Ordinal)
            || value.Contains("unauthorizedaccess", StringComparison.Ordinal)
            || value.Contains("eacces", StringComparison.Ordinal)
            || value.Contains("eperm", StringComparison.Ordinal);
    }

    /// <summary>
    /// Most committed effects are a concrete workspace change. Shell is intentionally more conservative: the tool host
    /// records a write-tier command as committed because it might have changed a file even when it exits unsuccessfully.
    /// For the progress reminder, a non-zero exit is evidence of no completed next step, not evidence of progress.
    /// </summary>
    private static async Task<bool> ChangedWorkspaceAsync(OperationRecord operation, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (operation.Effect != EffectCertainty.Committed)
        {
            return false;
        }

        if (!string.Equals(operation.Kind, "shell", StringComparison.Ordinal))
        {
            return true;
        }

        // A missing or malformed receipt must not turn an uncertain command into apparent progress.
        return await SuccessfulShellAsync(operation, blobs, cancellationToken).ConfigureAwait(false);
    }

    private static bool TimedOut(OperationRecord operation) => operation.State == OperationState.Failed
        && string.Equals(operation.Reason, ErrorCodes.ToolTimedOut.Value, StringComparison.Ordinal);

    private static bool Terminal(OperationState state) => state is OperationState.Denied or OperationState.Expired or OperationState.Voided
        or OperationState.Succeeded or OperationState.Failed or OperationState.Cancelled or OperationState.Interrupted;

    /// <summary>
    /// Freshness and repetition bookkeeping are host work around a model call, not additional model choices; and keeping the to-do
    /// list, the task state or a plan's draft records what was learnt rather than looking for more (2026-12-10: 49 to-do adds of a
    /// long run's first turn counted as observations and brought the reminder while the specification was still being read).
    /// </summary>
    private static bool CountsAsModelStep(OperationRecord operation) => operation.Kind is not "guard.identity" and not "context.freshness"
        and not KernelTools.Todo and not KernelTools.TaskState and not Goals.SpecFiles.Kind
        && !operation.Kind.StartsWith(KernelTools.SubmitPlan, StringComparison.Ordinal)
        && !operation.Kind.StartsWith("plan.", StringComparison.Ordinal)
        && !operation.Kind.EndsWith(".preview", StringComparison.Ordinal);
}
