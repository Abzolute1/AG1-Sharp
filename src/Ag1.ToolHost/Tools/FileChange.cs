using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// What <c>write</c> and <c>edit</c> share (design spec P3.4 contract 8, §7.7 PA-7): reading the file as it
/// is, refusing a change that expects another state, and either describing the change (a preview) or making it
/// atomically with the image of the file before as evidence.
/// </summary>
internal static class FileChange
{
    /// <summary>The file's bytes, or null when no file has that name.</summary>
    public static byte[]? ReadCurrent(WorkspaceHandle workspace, string path)
    {
        try
        {
            return workspace.ReadAllBytes(path);
        }
        catch (WorkspacePathException missing) when (missing.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }
    }

    /// <summary>The failed outcome for a file that is not in the state the call expects. It names the state the file is in.</summary>
    public static ToolOutcome Conflict(string path, Sha256Digest? current, Sha256Digest? expected, JsonElement data)
    {
        string message = $"'{Display(path)}' is not in the state the call expects (expected {ExpectedDigest.Format(expected)}, found {ExpectedDigest.Format(current)}); nothing was changed.";
        return ToolOutcome.Failed(new ToolFailure(ErrorCodes.PathCasMismatch.Value, ErrorClass.Conflict, message), new TargetChange(Display(path), current, After: null), data);
    }

    /// <summary>
    /// Sends the diff, and unless this is a preview replaces the file. <paramref name="current"/> is the file as
    /// it was read, null when it does not exist; it has already been compared with what the call expects.
    /// </summary>
    public static async ValueTask<ToolOutcome> ApplyAsync(ToolContext context, string path, byte[]? current, byte[] updated, string diff, bool preview, JsonElement data, CancellationToken cancellationToken)
    {
        Sha256Digest? before = current is null ? null : Sha256Digest.Compute(current);
        var target = new TargetChange(Display(path), before, Sha256Digest.Compute(updated));
        await context.Output.WriteAsync(ToolStreams.Diff, Encoding.UTF8.GetBytes(diff), cancellationToken).ConfigureAwait(false);
        if (preview)
        {
            return new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.None, data, Target: target);
        }

        if (context.Config.Tier == ContainmentTier.ReadOnly)
        {
            throw new WorkspacePathException(ErrorCodes.PathAccessDenied, "This tier cannot write to the workspace.");
        }

        if (current is not null)
        {
            // Equal text can still encode different bytes. Only an actual byte match is a no-op.
            if (diff.Length == 0 && current.AsSpan().SequenceEqual(updated))
            {
                return new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.None, data, Target: target);
            }

            await context.Output.WriteAsync(ToolStreams.Before, current, cancellationToken).ConfigureAwait(false);
        }

        return Replace(context.Workspace, path, updated, before, target, data);
    }

    /// <summary>A path as the tools show it: with <c>/</c> between its components.</summary>
    public static string Display(string path) => path.Replace('\\', '/');

    private static ToolOutcome Replace(WorkspaceHandle workspace, string path, byte[] updated, Sha256Digest? before, TargetChange target, JsonElement data)
    {
        try
        {
            IReadOnlyList<string> components = WorkspacePath.Parse(path).Components;
            if (components.Count > 1)
            {
                workspace.CreateDirectory(string.Join('\\', components.Take(components.Count - 1)));
            }

            workspace.WriteAtomic(path, updated, before);
            return new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.Committed, data, Target: target);
        }
        catch (WorkspacePathException changed) when (changed.Code == ErrorCodes.PathCasMismatch)
        {
            // Someone else wrote the file between the read and the replace; the replace was not made.
            return Conflict(path, workspace.DigestOf(path), before, data);
        }
        catch (WorkspacePathException unknown) when (unknown.Code == ErrorCodes.DurabilityUnknown)
        {
            // The file was replaced but does not read back as written: something changed, and what is there is not known.
            return new ToolOutcome(ToolStatus.Failed, EffectCertainty.Committed, data, ToolFailure.From(unknown), target with { After = null });
        }
    }
}
