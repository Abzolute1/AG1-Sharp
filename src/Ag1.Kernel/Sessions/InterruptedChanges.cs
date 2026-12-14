using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The file changes a restart interrupted (§7.4), looked up when the session is resumed, so that the model's next request says for
/// each whether it was applied. Moved out of <see cref="SessionActor"/> as it stands.
/// </summary>
internal static class InterruptedChanges
{
    /// <summary>Resolves every operation of the record whose effect can be looked up, from the call that proposed it; true when there was one.</summary>
    public static async Task<bool> ResolveAsync(SessionJournal journal, KernelPorts ports, KernelOptions options, IApprovalPresenter presenter, IReadOnlyList<FileChangeCall> changes, ToolResultResolver results, CancellationToken cancellationToken)
    {
        List<OperationRecord> unresolved = [.. journal.Record.Operations.Where(EffectResolver.CanResolve).OrderBy(static operation => operation.Id.Value)];
        if (unresolved.Count == 0)
        {
            return false;
        }

        ToolHostEnvironment environment = await ports.ToolHost.DescribeAsync(journal.Record.SessionId, journal.Record.WorkspaceId, cancellationToken).ConfigureAwait(false);
        (PolicyDocument policy, _) = await PolicyReader.LoadAsync(ports.Reader, cancellationToken).ConfigureAwait(false);
        foreach (OperationRecord operation in unresolved)
        {
            FileChangeCall? change = changes.FirstOrDefault(candidate => results.Find(candidate.Turn, candidate.CallId, candidate.Request, candidate.Call.Entry.Name, candidate.Call.ArgsCanonical.Span) == operation);
            if (change?.Call.PreviewArgsCanonical is { } probe)
            {
                var scope = new ExecutionScope(journal, ports, options, presenter, policy, environment, change.Turn, new PolicyWatch());
                await new EffectResolver(scope, new OperationExecutor(scope)).ResolveAsync(operation, change.Call.Entry, probe).ConfigureAwait(false);
            }
        }

        return true;
    }
}
