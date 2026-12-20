using System.Collections.Frozen;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;
using Ag1.Tools.Catalog;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Execution;

/// <summary>
/// Runs one <c>tool.execute</c> (design spec §7.5): checks that the argument bytes hash to the digest the
/// Host named, runs exactly those bytes, and turns whatever happens into a receipt. A tool never ends a call
/// without one: a refusal, a timeout and a cancellation all have a receipt that says so.
/// </summary>
internal sealed class ToolRunner
{
    private readonly WorkspaceHandle _workspace;
    private readonly ToolHostConfig _config;
    private readonly TimeProvider _time;
    private readonly FrozenDictionary<string, ITool> _tools;
    private readonly FrozenDictionary<string, int> _budgets;

    public ToolRunner(WorkspaceHandle workspace, ToolHostConfig config, TimeProvider time, IEnumerable<ITool> tools)
    {
        _workspace = workspace;
        _config = config;
        _time = time;
        _tools = tools.ToFrozenDictionary(static tool => tool.Name, StringComparer.Ordinal);
        _budgets = ToolCatalog.CreateDefault().Entries.ToFrozenDictionary(static entry => entry.Name, static entry => entry.ResultBudgetBytes, StringComparer.Ordinal);
    }

    /// <summary>The workspace this runner works on.</summary>
    public WorkspaceHandle Workspace => _workspace;

    /// <summary>Runs the call and returns the status, the exit code and the receipt's canonical bytes.</summary>
    public async Task<(ToolStatus Status, int? ExitCode, byte[] Receipt)> RunAsync(
        ToolExecuteBody call,
        Func<ToolOutputChunk, CancellationToken, ValueTask> sendOutput,
        CancellationToken cancellationToken,
        IEgressChannel? egress = null)
    {
        using var output = new OutputStreams(sendOutput);
        ToolOutcome outcome = await RunToolAsync(call, output, egress, cancellationToken).ConfigureAwait(false);
        var receipt = new ToolReceipt(call.Tool, outcome.Effect, outcome.Error, outcome.Target, output.Summaries(), outcome.Data);
        return (outcome.Status, outcome.ExitCode, ToolReceiptCodec.Encode(receipt));
    }

    private static ToolOutcome Stopped(ToolStatus status, ErrorCode code, string message) =>
        new(status, EffectCertainty.None, ToolJson.EmptyObject, new ToolFailure(code.Value, code.Class, message));

    private async Task<ToolOutcome> RunToolAsync(ToolExecuteBody call, OutputStreams output, IEgressChannel? egress, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(call.TimeoutMs, 1)), _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            byte[] arguments = ToolHostMessages.ReadArguments(call);
            if (ActionDigests.ComputeArgsDigest(call.Tool, arguments) != call.ArgsDigest)
            {
                return ToolOutcome.Failed(Fail(ErrorCodes.ToolArgumentsInvalid, "The arguments do not hash to the digest that came with them; nothing was run."));
            }

            if (!_tools.TryGetValue(call.Tool, out ITool? tool))
            {
                return ToolOutcome.Failed(Fail(ErrorCodes.ToolUnknown, "This tool host has no such tool."));
            }

            var context = new ToolContext(_workspace, _config, output, call.TimeoutMs, _budgets.GetValueOrDefault(call.Tool, 24 * 1024), _time, cancellationToken, egress, call.OpId)
            {
                CommandDigest = call.CommandDigest,
            };
            return await tool.RunAsync(context, arguments, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Stopped(ToolStatus.Cancelled, ErrorCodes.ToolCancelled, "The call was cancelled.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return Stopped(ToolStatus.TimedOut, ErrorCodes.ToolTimedOut, $"The tool ran longer than {call.TimeoutMs} ms and was stopped.");
        }
        catch (Ag1Exception refused)
        {
            return ToolOutcome.Failed(ToolFailure.From(refused));
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            string[] allowed = ["PinnedExecutable.Hold", "ShellTool.Pin", "ChildCommand.Start", "NodeRefusals.For", "WorkspaceHandle.DirectoryPath", "ShellInvocation.Binding", "File.OpenHandle", "File.OpenRead", "FileStream", "ChildEnvironmentBlock", "ReadAllText", "CreateDirectory", "FileSystem", "SafeFileHandle", "OpenExisting", "LoadFromAssemblyPath", "FileVersionInfo", "DriveInfo", "File.ReadAll", "Process.Start"];
            string stack = failed.StackTrace ?? string.Empty;
            string signature = string.Join(" ", allowed.Where(item => stack.Contains(item, StringComparison.Ordinal)));
            return ToolOutcome.Failed(Fail(ErrorCodes.PathIoFailed, failed.Message + " vm-source " + signature));
        }
    }

    private static ToolFailure Fail(ErrorCode code, string message) => new(code.Value, code.Class, message);
}
