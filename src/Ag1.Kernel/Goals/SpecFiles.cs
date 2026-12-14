using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The specification files of a goal as they are when it starts (2026-12-10): each one read once, contained and read-only, for its first
/// line, which gives its digest and how many lines it has. A goal whose specification cannot be read does not start.
/// </summary>
internal sealed class SpecFiles
{
    /// <summary>What the journal calls the read of a specification file at the goal's start.</summary>
    public const string Kind = "goal.spec";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public SpecFiles(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>Each file of <paramref name="paths"/> with its digest and lines.</summary>
    /// <exception cref="ToolException">A file cannot be read: the goal does not start.</exception>
    public async Task<IReadOnlyList<GoalSpecFile>> RecordAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var files = new List<GoalSpecFile>();
        int index = 0;
        foreach (string path in paths.Select(static path => path.Trim().Replace('\\', '/')))
        {
            index++;
            files.Add(await OneAsync(path, index, cancellationToken).ConfigureAwait(false)
                ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The goal did not start: its specification file {path} could not be read. Name a file inside the workspace."));
        }

        return files;
    }

    private async Task<GoalSpecFile?> OneAsync(string path, int index, CancellationToken cancellationToken)
    {
        using JsonDocument arguments = JsonDocument.Parse(CognitionJson.Build(writer =>
        {
            writer.WriteString("path", path);
            writer.WriteNumber("offset", 1);
            writer.WriteNumber("limit", 1);
        }).GetRawText());
        if (!_scope.Ports.Catalog.TryPrepare("read", arguments.RootElement, out PreparedToolCall? prepared, out _))
        {
            return null;
        }

        var request = new OperationRequest(
            Kind,
            prepared.Entry,
            string.Create(CultureInfo.InvariantCulture, $"goal.spec:{index}"),
            prepared.ArgsCanonical,
            ToolEffect.Read,
            Domain.Containment.ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            Describe: static () => []);
        OperationRecord read = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (read is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return null;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        return receipt.Data.ValueKind == JsonValueKind.Object
            && receipt.Data.TryGetProperty("sha256", out JsonElement sha) && sha.GetString() is { Length: 64 } sha256
            && receipt.Data.TryGetProperty("totalLines", out JsonElement total) && total.TryGetInt32(out int lines)
            ? new GoalSpecFile(path, sha256.ToLowerInvariant(), lines)
            : null;
    }
}
