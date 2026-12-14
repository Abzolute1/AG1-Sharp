using System.Collections.Concurrent;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The owner's stops of a session's background jobs, waiting to be recorded (plan revision 95, design notes
/// C39). The Host has already ended each job's process through its tool host; what is left is the record. The running turn
/// takes them before it next asks the model, and the actor at once when no turn runs. Each is recorded as the model's own calls are: a
/// <c>job</c> <c>status</c> read of the session's, under a call id of the owner's, whose settlement writes <c>job.exited</c>
/// with the end of the output. A job whose exit was already recorded is passed over.
/// </summary>
public sealed class OwnerJobStops
{
    /// <summary>The start of the call id of a recording, which no model's call is given.</summary>
    public const string CallPrefix = "owner-stop-";

    private const string JobTool = "job";

    private readonly ConcurrentQueue<JobId> _waiting = new();

    /// <summary>Whether no stop waits to be recorded.</summary>
    public bool IsEmpty => _waiting.IsEmpty;

    /// <summary>Queues the record of <paramref name="job"/>'s stop, from any thread.</summary>
    public void Add(JobId job) => _waiting.Enqueue(job);

    /// <summary>
    /// Records every stop that waits when no turn runs: under the session's last turn, as an undo's probes are. Nothing it meets
    /// escapes: a stop it cannot record leaves the job ended, and its exit to the job's next call or to recovery.
    /// </summary>
    internal async Task RecordBetweenTurnsAsync(Sessions.SessionJournal journal, KernelPorts ports, KernelOptions options, Domain.Ports.IApprovalPresenter presenter, CancellationToken cancellationToken)
    {
        Sessions.SessionRecord record = journal.Record;
        if (IsEmpty || record.State != Domain.StateMachines.SessionState.Active || record.Turns.Count == 0)
        {
            return;
        }

        try
        {
            Domain.Tools.ToolHostEnvironment environment = await ports.ToolHost.DescribeAsync(record.SessionId, record.WorkspaceId, cancellationToken).ConfigureAwait(false);
            (Domain.Policy.PolicyDocument policy, _) = await Sessions.PolicyReader.LoadAsync(ports.Reader, cancellationToken).ConfigureAwait(false);
            var scope = new ExecutionScope(journal, ports, options, presenter, policy, environment, record.Turns[^1].Id, new PolicyWatch());
            await RecordAsync(scope, new OperationExecutor(scope), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unrecorded) when (!Turns.Unexpected.IsFatal(unrecorded))
        {
            // The job's process has ended all the same; its next call, or recovery, records how.
        }
    }

    /// <summary>Records every stop that waits, through <paramref name="executor"/>, under <paramref name="scope"/>'s turn.</summary>
    internal async Task RecordAsync(ExecutionScope scope, OperationExecutor executor, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _waiting.TryDequeue(out JobId job))
        {
            if (!scope.Record.Jobs.IsRunning(job))
            {
                continue;
            }

            string id = TypedId.Format(job);
            JsonElement arguments = CognitionJson.Build(writer =>
            {
                writer.WriteString("action", "status");
                writer.WriteString("jobId", id);
            });
            var call = new ToolCallBlock(CallPrefix + id, JobTool, arguments);
            if (scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _))
            {
                await new JobCalls(scope, executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
