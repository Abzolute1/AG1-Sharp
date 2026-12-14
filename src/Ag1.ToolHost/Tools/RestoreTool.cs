using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>restore</c> (design spec P4.4 contract 18; plan revision 50, design notes U3):
/// puts a file back as it was before a write or an edit, if and only if it is still exactly what that change left.
/// Internal: never in the model's catalog, run only as the Kernel's <c>undo.restore</c> after the owner approved the
/// undo. With content it replaces the file atomically, as <c>write</c> does; without, it removes the file the change
/// created. The content is base64, so a file that is not text comes back byte for byte.
/// </summary>
internal sealed class RestoreTool : ITool
{
    public string Name => ToolNames.Restore;

    public ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        RestoreArguments call = ToolJson.ReadArguments<RestoreArguments>(arguments.Span);
        if (!ExpectedDigest.TryParse(call.ExpectedSha256, out Sha256Digest? expected) || expected is not { } after)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "expectedSha256 is the 64 lowercase hex digits of the file as the change left it.");
        }

        byte[]? content = Decode(call.ContentBase64);
        if (context.Config.Tier == ContainmentTier.ReadOnly)
        {
            throw new WorkspacePathException(ErrorCodes.PathAccessDenied, "This tier cannot write to the workspace.");
        }

        var target = new TargetChange(FileChange.Display(call.Path), after, content is null ? null : Sha256Digest.Compute(content));
        JsonElement data = ToolJson.WriteData(new RestoreData(Removed: content is null, content?.Length ?? 0));
        try
        {
            if (content is null)
            {
                context.Workspace.RemoveExpected(call.Path, after);
            }
            else
            {
                context.Workspace.WriteAtomic(call.Path, content, after);
            }

            return ValueTask.FromResult(new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.Committed, data, Target: target));
        }
        catch (WorkspacePathException changed) when (changed.Code == ErrorCodes.PathCasMismatch)
        {
            // The file is no longer what the change left: nothing was written or removed.
            return ValueTask.FromResult(FileChange.Conflict(call.Path, context.Workspace.DigestOf(call.Path), after, data));
        }
        catch (WorkspacePathException unknown) when (unknown.Code == ErrorCodes.DurabilityUnknown)
        {
            return ValueTask.FromResult(new ToolOutcome(ToolStatus.Failed, EffectCertainty.Committed, data, ToolFailure.From(unknown), target with { After = null }));
        }
    }

    private static byte[]? Decode(string? base64)
    {
        if (base64 is null)
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException malformed)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "contentBase64 is not base64.", malformed);
        }
    }
}
