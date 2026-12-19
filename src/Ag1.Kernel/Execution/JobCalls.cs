using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The model's <c>job</c> calls (design spec P4.4 contract 15; plan revision 51, J1 to J7). Every action runs in
/// T2 in Standard and locked-down modes, or T4 in Full access where the session's normal-user local tools live. The
/// policy is told the action's own effect. A start's intent is in the journal before the process is launched; its
/// process id comes with the outcome. An exit is recorded, with the end of the output as an artifact, by the first
/// call that sees it.
/// </summary>
internal sealed class JobCalls
{
    private const string OutputSelector = "output";
    private const string JobTool = "job";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public JobCalls(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    private SessionRecord Record => _scope.Record;

    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        string action = call.Arguments.GetProperty("action").GetString()!;
        bool start = string.Equals(action, "start", StringComparison.Ordinal);
        Sha256Digest? command = start ? _scope.Ports.Catalog.CommandDigest(prepared, _scope.Environment) : null;
        if (Refusal(call.Arguments, start, command) is { } refusal)
        {
            await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, refusal), cancellationToken).ConfigureAwait(false);
            return;
        }

        JobId job = start ? JobId.New(_scope.Ports.Ids) : JobId.Parse(call.Arguments.GetProperty("jobId").GetString()!);
        OperationRecord? proposed = null;
        ToolEffect effect = start || string.Equals(action, "stop", StringComparison.Ordinal) ? ToolEffect.Execute : ToolEffect.Read;
        ContainmentTier tier = _scope.Mode == SessionMode.FullAccess && _scope.CurrentEnvironment.Tiers.Contains(ContainmentTier.HostControl)
            ? ContainmentTier.HostControl
            : ContainmentTier.Write;
        if (!start)
        {
            // Status, tail and stop address the original process, even after a mode change.
            tier = Record.FindOperation(Record.Jobs.StartedBy(job))?.Tier ?? ContainmentTier.Write;
        }

        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            effect,
            tier,
            MutatesWorkspace: effect == ToolEffect.Execute,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            () => _scope.Ports.Catalog.Describe(prepared, _scope.Environment, preview: null),
            CommandDigest: command)
        {
            HostArguments = HostArguments(call.Arguments, job),
            AfterProposed = operation =>
            {
                proposed = operation;
                return Task.CompletedTask;
            },
            BeforeSend = start ? async _ => await _scope.Journal.AppendAsync(new JobIntent(job, proposed!.Id, command!.Value)).ConfigureAwait(false) : null,
            Settles = (operation, receipt, streams) => SettleAsync(job, start, operation, receipt, streams),
        };
        await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why the call cannot run, found before it is proposed; null when it can.</summary>
    private ToolException? Refusal(JsonElement arguments, bool start, Sha256Digest? command)
    {
        if (GoalMachine.IsPlanned(_scope.Phase))
        {
            return new ToolException(ErrorCodes.ToolArgumentsInvalid, "No background job runs while the goal is being planned; nothing was started. Put it in your plan; it can run once the user accepts the plan.");
        }

        if (start && command is null)
        {
            // A command is bound to the interpreter that runs it; without one in the session nothing can start.
            return new ToolException(ErrorCodes.ToolArgumentsInvalid, "The shell the job names is not available in this session; nothing was started.");
        }

        if (start)
        {
            return Record.Jobs.Live >= JobsRecord.MaxLive || Record.Jobs.Count >= JobsRecord.MaxRecords
                ? new ToolException(ErrorCodes.JobLimitReached, $"This session has {JobsRecord.MaxLive} jobs running, or {JobsRecord.MaxRecords} jobs in all; nothing was started.")
                : null;
        }

        return JobId.TryParse(arguments.GetProperty("jobId").GetString(), out JobId job) && Record.Jobs.Has(job)
            ? null
            : new ToolException(ErrorCodes.ToolArgumentsInvalid, "This session started no job of that id.");
    }

    private async Task<IReadOnlyList<EventPayload>> SettleAsync(JobId job, bool start, OperationRecord operation, ToolReceipt receipt, IReadOnlyDictionary<string, BlobReference> streams)
    {
        JsonElement data = receipt.Data;
        string? state = data.TryGetProperty("state", out JsonElement found) ? found.GetString() : null;
        if (start)
        {
            return string.Equals(state, "running", StringComparison.Ordinal) && data.TryGetProperty("pid", out JsonElement pid) && pid.ValueKind == JsonValueKind.Number
                ? [new JobRunning(job, pid.GetInt32())]
                : [];
        }

        // A live job the tool host no longer knows ended with an earlier tool host of this session, whose containment ended its
        // process when it was replaced, and its end was not seen: it is marked unknown, as recovery marks one of an earlier
        // epoch, so that it cannot hold the goal's complete for ever (2026-12-12).
        if (string.Equals(state, "lost", StringComparison.Ordinal) && Record.Jobs.IsLive(job))
        {
            return [new JobUnknown(job)];
        }

        // The first call that sees the exit records it, with the end of the output (J4).
        if (!string.Equals(state, "exited", StringComparison.Ordinal) || !Record.Jobs.IsRunning(job)
            || !data.TryGetProperty("exitCode", out JsonElement code) || code.ValueKind != JsonValueKind.Number)
        {
            return [];
        }

        // A job that wrote nothing has an empty output, which is kept all the same.
        BlobReference output = streams.TryGetValue(OutputSelector, out BlobReference sent) ? sent : await ReceiptStore.StoreAsync(_scope.Ports.Blobs, ReadOnlyMemory<byte>.Empty).ConfigureAwait(false);

        ArtifactId artifact = ArtifactId.New(_scope.Ports.Ids);
        return
        [
            new ArtifactRecorded(artifact, ArtifactKind.Output, output.Digest, output.Size, JobTool, operation.Id, Selector: OutputSelector),
            new JobExited(job, code.GetInt32(), artifact),
        ];
    }

    private static byte[] HostArguments(JsonElement arguments, JobId job)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in arguments.EnumerateObject().Where(static property => !string.Equals(property.Name, "jobId", StringComparison.Ordinal)))
            {
                property.WriteTo(writer);
            }

            writer.WriteString("jobId", TypedId.Format(job));
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }
}
