using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Kernel;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Sessions;

/// <summary>
/// Reads a workspace's project instructions (2026-12-10): the first of <see cref="InstructionsFile.FileNames"/> that is a regular file in
/// the root of the granted folder, matched whatever its case, through the workspace's own handle, which never follows a link out of it.
/// A directory or a link of that name is passed over as if it were not there; a hard link is a file of the folder, as <c>read</c> takes
/// it. At most <see cref="InstructionsFile.MaxBytes"/> are read;
/// the Kernel decides what of them the model is given. A folder that cannot be opened or read gives nothing.
/// </summary>
internal static class ProjectInstructionsFile
{
    /// <summary>The instructions of <paramref name="grant"/>'s folder; null when it holds no such file or cannot be read.</summary>
    public static InstructionsRead? Read(WorkspaceGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        try
        {
            using WorkspaceHandle workspace = WorkspaceHandle.Open(grant, new CryptoRandomSource());
            IReadOnlyList<WorkspaceEntry> root = workspace.List(path: null, out bool truncated);
            foreach (string name in InstructionsFile.FileNames)
            {
                // The folder's own spelling of the name is the one kept; one spelled exactly so comes first where a folder holds several.
                WorkspaceEntry[] matching = [.. root.Where(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)).OrderBy(entry => !string.Equals(entry.Name, name, StringComparison.Ordinal)).ThenBy(static entry => entry.Name, StringComparer.Ordinal)];
                IEnumerable<string> candidates = matching.Length == 0 && truncated ? [name] : matching.Where(static entry => !entry.IsDirectory && !entry.IsReparsePoint).Select(static entry => entry.Name);
                foreach (string candidate in candidates)
                {
                    if (Load(workspace, candidate) is { } read)
                    {
                        return read;
                    }
                }
            }

            return null;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or WorkspacePathException)
        {
            return null;
        }
    }

    /// <summary>The file <paramref name="name"/> in the root, read; null when it cannot be opened as a regular file.</summary>
    private static InstructionsRead? Load(WorkspaceHandle workspace, string name)
    {
        try
        {
            using FileStream file = workspace.OpenRead(name);
            long length = file.Length;
            byte[] start = new byte[(int)Math.Min(length, InstructionsFile.MaxBytes)];
            int read = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            return new InstructionsRead(new InstructionsFile(name, start.AsSpan(0, read), length));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or WorkspacePathException)
        {
            return null;
        }
    }
}
