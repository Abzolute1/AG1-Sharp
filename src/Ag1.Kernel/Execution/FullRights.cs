using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The way past the sandbox (2026-12-03, <see cref="AccessLevels"/>): a <c>shell</c> command that ran contained and failed for a
/// reason the sandbox hints recognise (a named pipe, the folders above the workspace, the network, a program the sandbox did not
/// find and the user's own PATH has), or whose sandbox Windows had no room to start (the sign-in's table of sandboxes full, until the user signs out), is
/// offered once more, the same command in the host-control tier, with the user's own rights. In Standard the policy
/// asks the user (once, or for the rest of the session); in Full access it runs; Locked down never offers it. Either way the
/// model hears of it in one line, from <see cref="Line"/>, and the second run is an operation of its own, journaled like any.
/// </summary>
internal sealed class FullRights
{
    /// <summary>The tool whose commands are offered again: the catalog's <c>shell</c>.</summary>
    public const string Shell = "shell";

    /// <summary>What stopped a call whose sandbox Windows had no room to start.</summary>
    public const string Room = "room";

    /// <summary>What the tool host names a command it refused as process control: AG1's rule, which no tier lifts.</summary>
    public const string ProcessControl = "process-control";

    /// <summary>What the tool host names a command that ran a program the sandbox could not find.</summary>
    public const string Program = "program";

    /// <summary>The most programs a tool host's receipt names as missing (<c>SandboxHints.MaxMissing</c>).</summary>
    private const int MaxMissing = 8;

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public FullRights(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>
    /// Whether an ordinary shell command in Full access starts in the host-control tier: the owner's normal,
    /// non-elevated Windows account. Standard still begins in the contained write tier and can offer one exact
    /// replay after a recognised sandbox block; locked-down mode never receives this tier.
    /// </summary>
    public static bool StartsWithOwnersRights(SessionMode mode, string tool, ContainmentTier tier, bool hostControlAvailable) =>
        mode == SessionMode.FullAccess
        && string.Equals(tool, Shell, StringComparison.Ordinal)
        && tier == ContainmentTier.Write
        && hostControlAvailable;

    /// <summary>The call id of the run with full rights of the call keyed <paramref name="callId"/>; at most 256 characters.</summary>
    public static string CallIdOf(string callId) => ActionDigests.FullRightsCallId(callId);

    /// <summary>What the sandbox stopped in a <c>shell</c> receipt, as the tool host named it; null when nothing of it.</summary>
    public static string? BlockedBy(ToolReceipt receipt) =>
        receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("blocked", out JsonElement blocked) && blocked.ValueKind == JsonValueKind.String
            ? blocked.GetString()
            : null;

    /// <summary>
    /// What stopped a <c>shell</c> call: what the tool host named in its receipt, or <c>room</c> when its sandbox could not start
    /// because Windows has no room for a new one (2026-12-03); null when the sandbox stopped nothing. A command refused as process
    /// control is refused by AG1's own rule in every tier, not by the sandbox, so it is never offered again (review of 2026-12-10).
    /// </summary>
    public static string? StoppedBy(ToolReceipt receipt) => BlockedBy(receipt) switch
    {
        ProcessControl => null,
        { } blocked => blocked,
        null => string.Equals(receipt.Error?.Code, ErrorCodes.ContainmentNoRoomForNewSandbox.Value, StringComparison.Ordinal) ? Room : null,
    };

    /// <summary>
    /// The line the model reads above the result of a call that was offered to run with full rights: what happened to it, in few
    /// words. <paramref name="second"/> is the second run's operation.
    /// </summary>
    public static string Line(OperationRecord second) => second.State switch
    {
        // 2026-12-10: a shell test that passed only here read as proof that check would pass, and check failed in the sandbox.
        OperationState.Succeeded or OperationState.Failed => "note: the sandbox blocked this command, so it ran again with the user's full rights; this is that run. "
            + "What it shows holds outside the sandbox only: check runs in the sandbox and is never run again, so a check that needs what was blocked fails.\n",
        OperationState.Denied when string.Equals(second.Reason, Reasons.UserDenied, StringComparison.Ordinal) => "note: the sandbox blocked this command, and the user chose not to run it with full rights.\n",
        OperationState.Denied when string.Equals(second.Reason, Reasons.Unattended, StringComparison.Ordinal) => "note: the sandbox blocked this command; nobody is at the terminal to approve running it with full rights, so it was not run.\n",
        OperationState.Denied => "note: the sandbox blocked this command; it was not run with full rights (" + second.Reason + ").\n",
        OperationState.Expired => "note: the sandbox blocked this command; nobody answered the question to run it with full rights.\n",
        _ => "note: the sandbox blocked this command; the run with full rights did not complete.\n",
    };

    /// <summary>
    /// After a run with full rights whose output shows GitHub refused it a sign-in (GitHub stage 2): why, and what works instead; empty
    /// otherwise. Such commands find no GitHub sign-in unless the owner allowed it.
    /// </summary>
    public static string GitHubNote(string output) =>
        output is not null && (output.Contains("for 'https://github.com", StringComparison.Ordinal) || output.Contains("git@github.com: Permission denied", StringComparison.Ordinal) || output.Contains("gh auth login", StringComparison.Ordinal))
            ? "note: commands run with full rights find no GitHub sign-in unless the user allows it in Settings, GitHub. Push, pull, fetch and clone with the github tool instead.\n"
            : string.Empty;

    /// <summary>Offers <paramref name="request"/> again with full rights when <paramref name="ran"/> shows the sandbox stopped it.</summary>
    public async Task<OperationRecord> AfterAsync(OperationRequest request, OperationRecord ran, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested
            || !string.Equals(request.Entry.Name, Shell, StringComparison.Ordinal)
            || request.Tier != ContainmentTier.Write
            || ran is not { State: OperationState.Succeeded or OperationState.Failed, ResultDigest: { } digest }
            || _scope.Mode is not (SessionMode.Standard or SessionMode.FullAccess)
            || !_scope.CurrentEnvironment.Tiers.Contains(ContainmentTier.HostControl))
        {
            return ran;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        if (StoppedBy(receipt) is not { } blocked)
        {
            return ran;
        }

        // A program the sandbox did not find is offered only when the run with full rights would find every one the command lacked
        // (2026-12-11): a typo or a Unix habit (tail, head, grep) fails there the same way, after sending the whole command outside.
        IReadOnlyList<string> missing = MissingOf(receipt);
        if (string.Equals(blocked, Program, StringComparison.Ordinal) && !await FoundOutsideAsync(missing, cancellationToken).ConfigureAwait(false))
        {
            return ran;
        }

        OperationRequest again = request with
        {
            CallId = CallIdOf(request.CallId),
            Tier = ContainmentTier.HostControl,
            Describe = () =>
            [
                new ApprovalField("Runs as", "You, outside the sandbox: it can read and change anything your account can, and reach the network."),
                new ApprovalField("Why", Why(blocked, missing)),
                .. request.Describe(),
            ],
        };
        return await _executor.RunAsync(again, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The names a <c>shell</c> receipt says the command could not find (<c>missing</c>); empty when it names none.</summary>
    public static IReadOnlyList<string> MissingOf(ToolReceipt receipt) =>
        receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("missing", out JsonElement missing) && missing.ValueKind == JsonValueKind.Array
            ? [.. missing.EnumerateArray().Where(static name => name.ValueKind == JsonValueKind.String).Select(static name => name.GetString()!).Where(static name => name.Length > 0)]
            : [];

    /// <summary>Whether the run with full rights would find every one of <paramref name="missing"/>; false for none, or with no way to look.</summary>
    private async Task<bool> FoundOutsideAsync(IReadOnlyList<string> missing, CancellationToken cancellationToken)
    {
        // The tool host keeps at most eight names; a receipt with more is none it wrote, and is not looked into.
        if (missing.Count is 0 or > MaxMissing || _scope.Ports.FullRightsFinds is not { } finds)
        {
            return false;
        }

        foreach (string name in missing)
        {
            if (!await finds(name, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Why the sandbox stopped it, as the approver reads it. Each holds for what still reaches here (2026-12-11): an item cmdlet's
    /// refusal no longer blocks, and a missing program only when the user's own PATH has it.
    /// </summary>
    private static string Why(string blocked, IReadOnlyList<string> missing) => blocked switch
    {
        "pipe" => "The sandbox stopped it: it needs a named pipe, which no sandbox can create (dotnet test, parallel builds, Python workers, Node child processes).",
        "folders" => "The sandbox stopped it: it needs to inspect a folder outside this session's workspace (for example, folders above it, git init or some Node tools).",
        "network" => "The sandbox stopped it: it needs the network, which the sandbox does not have (a restore, an install, a fetch or push).",
        Program => "The sandbox stopped it: it runs " + string.Join(", ", missing) + ", which the sandbox cannot find but your own PATH has.",
        Room => "The sandbox could not start: Windows has no room for new sandboxes until you sign out of Windows and back in, or restart it.",
        _ => "The sandbox stopped it.",
    };
}
