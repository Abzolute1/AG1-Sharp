using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// A session's scratch directories: <c>&lt;data root&gt;\sessions\&lt;sessionId&gt;\scratch-&lt;container&gt;</c>, one for each
/// container the session launches in (<c>t1</c>, <c>t2</c>, <c>t3</c> and the verifiers' <c>vf</c>), each writable through
/// that container's own capability and no other (design spec P2.4 contract 4; audit 2026-12-02, C2). It is the
/// child's current directory and the target of every redirected profile variable, so a contained process has somewhere
/// of its own to write; and what one container writes there, a <c>.gitconfig</c> or an <c>.npmrc</c>, never becomes
/// another's configuration.
/// </summary>
internal static class SessionScratch
{
    private const string OwnerFile = "workspace";

    /// <summary>The name of a container's scratch directory inside its session's directory.</summary>
    public static string DirectoryName(ContainmentTier tier, ContainerRole role) => "scratch-" + CapabilityNames.Container(tier, role);

    /// <summary>
    /// Creates the directories of the container that <paramref name="tier"/> and <paramref name="role"/> name when they do
    /// not exist, and returns them. A session belongs to one workspace. <paramref name="containerProfile"/> is the profile the
    /// container runs in.
    /// </summary>
    /// <exception cref="ContainmentException">The tier has no container for the role, or the session belongs to another workspace.</exception>
    public static ScratchDirectories Ensure(string dataRoot, WorkspaceId workspaceId, SessionId sessionId, ContainmentTier tier, ContainerRole role, string containerProfile)
    {
        string session = Path.Combine(dataRoot, "sessions", sessionId.ToString());
        string root = Path.Combine(session, DirectoryName(tier, role));
        Directory.CreateDirectory(root);
        RecordOwner(session, workspaceId, sessionId);

        // The folders between the data root and the scratch directory are the product's own; the container passes through
        // them and reads their attributes, as it does the folders above the data root (audit 2026-12-02, W).
        TraverseFolders.Ensure([Path.GetDirectoryName(session)!, session]);

        string sid = CapabilitySids.Derive(CapabilityNames.SessionScratch(sessionId, tier, role));
        if (!DirectoryAcl.HasEntry(root, sid))
        {
            DirectoryAcl.Grant(root, (sid, DirectoryAcl.Modify));
        }

        var directories = new ScratchDirectories(
            root,
            Path.Combine(root, "profile"),
            Path.Combine(root, "profile", "AppData", "Roaming"),
            LocalOf(root),
            Path.Combine(root, "tmp"));
        Directory.CreateDirectory(directories.Roaming);
        Directory.CreateDirectory(directories.Local);
        Directory.CreateDirectory(directories.Temp);

        // For a process in an AppContainer the operating system itself rewrites LOCALAPPDATA to
        // <LOCALAPPDATA>\Packages\<profile>\AC and TEMP and TMP to its Temp subdirectory. Because the value it
        // starts from is the one set here, the result is still inside the scratch directory; it only has to exist.
        Directory.CreateDirectory(ContainerTemp(directories.Local, containerProfile));
        return directories;
    }

    /// <summary>The directory that stands in for <c>%LOCALAPPDATA%</c> in the scratch directory <paramref name="root"/>.</summary>
    internal static string LocalOf(string root) => Path.Combine(root, "profile", "AppData", "Local");

    /// <summary>The <c>TEMP</c> Windows gives a process of <paramref name="containerProfile"/> whose <c>LOCALAPPDATA</c> is <paramref name="local"/>.</summary>
    internal static string ContainerTemp(string local, string containerProfile) => Path.Combine(local, "Packages", containerProfile, "AC", "Temp");

    /// <summary>Deletes the scratch directories of every session of a workspace and returns how many were deleted.</summary>
    public static async ValueTask<int> DeleteForWorkspaceAsync(string dataRoot, WorkspaceId workspaceId, TimeProvider clock, CancellationToken cancellationToken)
    {
        string sessions = Path.Combine(dataRoot, "sessions");
        if (!Directory.Exists(sessions))
        {
            return 0;
        }

        int deleted = 0;
        foreach (string session in Directory.GetDirectories(sessions))
        {
            string owner = Path.Combine(session, OwnerFile);
            for (int attempt = 0; BelongsTo(session, owner, workspaceId); attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    DeleteSession(session, owner, workspaceId);
                    deleted++;
                    break;
                }
                catch (IOException busy) when (attempt < 6 && (busy.HResult & 0xffff) is 32 or 33 or 145)
                {
                    // Windows can retain a profile handle briefly after the last job process exits. Retry sharing and
                    // locking violations and a directory still draining its children. A persistent lock fails the revoke.
                    await Task.Delay(TimeSpan.FromMilliseconds(25 << attempt), clock, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return deleted;
    }

    private static bool BelongsTo(string session, string owner, WorkspaceId workspaceId) =>
        File.Exists(owner) && !File.GetAttributes(session).HasFlag(FileAttributes.ReparsePoint)
        && string.Equals(ReadShared(owner), workspaceId.ToString(), StringComparison.Ordinal);

    private static void DeleteSession(string session, string owner, WorkspaceId workspaceId)
    {
        // Keep the marker until every child is gone. A partial removal must be discoverable by a later revoke.
        DeleteContents(session, owner);
        File.Delete(owner);
        try
        {
            Directory.Delete(session, recursive: false);
        }
        catch (Exception blocked) when (blocked is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(session) && !File.GetAttributes(session).HasFlag(FileAttributes.ReparsePoint) && !File.Exists(owner))
            {
                using var file = new FileStream(owner, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(file);
                writer.Write(workspaceId.ToString());
            }

            throw;
        }
    }

    /// <summary>
    /// Deletes the copies of a project that strength checks left in the temporary folders of every session's scratch directories when
    /// their Host was killed (break-it pass, 2026-12-11): folders named <c>ag1s-s</c> and eight hexadecimal digits, as the tool host names
    /// them, in the scratch directory's <c>tmp</c> and in the temporary folder Windows gives its container. Links in them are removed as
    /// links. Run by the Host at its start, before any tool host runs; returns how many were deleted. One that cannot be deleted is left.
    /// </summary>
    public static int DeleteStrengthCopies(string dataRoot)
    {
        string sessions = Path.Combine(dataRoot, "sessions");
        if (!Directory.Exists(sessions))
        {
            return 0;
        }

        int deleted = 0;
        foreach (string scratch in Directory.EnumerateDirectories(sessions).SelectMany(static session => Directory.EnumerateDirectories(session, "scratch-*")))
        {
            string packages = Path.Combine(LocalOf(scratch), "Packages");
            IEnumerable<string> temps = Directory.Exists(packages)
                ? Directory.EnumerateDirectories(packages).Select(static profile => Path.Combine(profile, "AC", "Temp")).Prepend(Path.Combine(scratch, "tmp"))
                : [Path.Combine(scratch, "tmp")];
            foreach (string copy in temps.Where(Directory.Exists).SelectMany(static temp => Directory.EnumerateDirectories(temp, "ag1s-s*")).Where(static copy => IsStrengthCopy(Path.GetFileName(copy))))
            {
                try
                {
                    DeleteTree(copy);
                    deleted++;
                }
                catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
                {
                    // Left for the next start, or for the workspace's revoke.
                }
            }
        }

        return deleted;
    }

    private static bool IsStrengthCopy(string name) =>
        name.Length == "ag1s-s".Length + 8 && name.StartsWith("ag1s-s", StringComparison.Ordinal) && name[6..].All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// Deletes a directory and everything in it, each link (a junction, a symbolic link) removed as a link and never entered (break-it pass,
    /// 2026-12-11). A strength check whose Host was killed leaves a copy whose <c>node_modules</c> is a junction to the workspace's;
    /// <see cref="Directory.Delete(string, bool)"/> refuses such a junction to a user who is not an administrator, which would stop the
    /// workspace's revoke halfway.
    /// </summary>
    private static void DeleteTree(string directory)
    {
        DeleteContents(directory, null);
        Directory.Delete(directory, recursive: false);
    }

    private static void DeleteContents(string directory, string? keep)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (string.Equals(entry, keep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FileAttributes attributes = File.GetAttributes(entry);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) || !attributes.HasFlag(FileAttributes.Directory))
            {
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                {
                    File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
                }

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    // A link to a directory: removing it removes the link alone.
                    Directory.Delete(entry, recursive: false);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            else
            {
                DeleteTree(entry);
            }
        }
    }

    /// <summary>
    /// Writes which workspace the session belongs to beside the scratch directory, outside what the contained
    /// process can write, so that revoking the workspace finds the session's scratch directory again.
    /// </summary>
    private static void RecordOwner(string session, WorkspaceId workspaceId, SessionId sessionId)
    {
        // Launches of one session may run at once: the file appears whole, by a rename, and the first to rename it wins.
        string owner = Path.Combine(session, OwnerFile);
        if (!File.Exists(owner))
        {
            string staged = Path.Combine(session, OwnerFile + "." + Path.GetRandomFileName());
            File.WriteAllText(staged, workspaceId.ToString());
            try
            {
                File.Move(staged, owner, overwrite: false);
                return;
            }
            catch (IOException) when (File.Exists(owner))
            {
                File.Delete(staged);
            }
        }

        if (!string.Equals(ReadShared(owner), workspaceId.ToString(), StringComparison.Ordinal))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"Session {sessionId} belongs to another workspace than {workspaceId}.");
        }
    }

    /// <summary>
    /// The owner file's text, read sharing everything: a launch renaming its copy at that moment holds the file with delete access,
    /// which a read that shares only reading is refused against (seen 2026-12-03 with 64 launches of one session at once).
    /// </summary>
    private static string ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }
}
