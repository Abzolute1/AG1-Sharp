using System.Security.Cryptography;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// An executable file that is held open from the moment it was hashed until the process exists
/// (design spec §7.8 step 1). The handle shares reading only, so while it is held nobody can write, rename or
/// delete the file: the bytes that were hashed are the bytes that run.
/// </summary>
public sealed class PinnedExecutable : IDisposable
{
    private readonly SafeFileHandle _handle;

    private PinnedExecutable(SafeFileHandle handle, string path, Sha256Digest digest, ulong volumeSerial, UInt128 fileId, long size)
    {
        _handle = handle;
        Path = path;
        Sha256 = digest;
        VolumeSerial = volumeSerial;
        FileId = fileId;
        Size = size;
    }

    /// <summary>The final path of the file.</summary>
    public string Path { get; }

    /// <summary>The digest of the file's content.</summary>
    public Sha256Digest Sha256 { get; }

    /// <summary>The serial of the volume that holds the file (§7.8 step 1, revision 13).</summary>
    public ulong VolumeSerial { get; }

    /// <summary>The file's 128-bit id on its volume.</summary>
    public UInt128 FileId { get; }

    /// <summary>The file's size in bytes, which is also the number of bytes hashed.</summary>
    public long Size { get; }

    /// <summary>
    /// Resolves and pins an executable. A bare name is looked up in <paramref name="searchDirectories"/> only; a
    /// full path is taken as given; anything else is refused, because nothing is ever resolved against the
    /// workspace or the working directory.
    /// </summary>
    public static PinnedExecutable Resolve(string executable, IReadOnlyList<string> searchDirectories, WorkspaceGrant grant, ContainmentTier tier)
    {
        // A read-only tier never runs a workspace binary directly: the workspace is what the model may have written.
        string? forbiddenRoot = tier == ContainmentTier.ReadOnly ? grant.RootPath : null;
        PinnedExecutable? pinned = null;
        foreach (string candidate in Candidates(executable, searchDirectories))
        {
            pinned = TryPin(candidate, forbiddenRoot);
            if (pinned is not null)
            {
                break;
            }
        }

        return pinned ?? throw new ContainmentException(
            ErrorCodes.ExecutableNotFound,
            $"'{executable}' was not found. Executables are looked up in the launcher's own directories, never in the workspace or the working directory.");
    }
    /// <summary>
    /// Pins the executable at <paramref name="fullPath"/> as <see cref="Resolve"/> pins one it found (§7.8 step 1;
    /// revision 19, S-P3-12: the interpreters of <c>shell</c>, at admission and before every command).
    /// </summary>
    /// <exception cref="ContainmentException"><c>ExecutableNotFound</c> when there is no such file; <c>ExecutableRefused</c> when it is reached through a link, cannot be held, or does not tell its identity and size.</exception>
    public static PinnedExecutable Pin(string fullPath) =>
        TryPin(System.IO.Path.GetFullPath(fullPath), forbiddenRoot: null)
        ?? throw new ContainmentException(ErrorCodes.ExecutableNotFound, $"'{fullPath}' does not exist.");

    /// <summary>
    /// Holds the executable at <paramref name="fullPath"/> opened by that path with read sharing only, and reads its
    /// identity, size and digest from the held handle. For the tool host inside a container, where the walk of
    /// <see cref="Pin"/> cannot open the drive root (plan revision 20): the caller compares what it reads with an
    /// identity pinned through the walk, so a link or a file put in its place is refused all the same.
    /// </summary>
    /// <exception cref="ContainmentException"><c>ExecutableNotFound</c> when there is no such file; <c>ExecutableRefused</c> when it cannot be held or does not tell its identity and size.</exception>
    public static PinnedExecutable Hold(string fullPath)
    {
        string path = System.IO.Path.GetFullPath(fullPath);
        SafeFileHandle? file = null;
        try
        {
            file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            (ulong volumeSerial, UInt128 fileId, long size) = Identify(file, path);
            (Sha256Digest digest, long hashed) = Hash(file);
            if (hashed != size)
            {
                throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{path}' is {size} bytes long, but {hashed} bytes of it were hashed.");
            }

            var held = new PinnedExecutable(file, path, digest, volumeSerial, fileId, size);
            file = null;
            return held;
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ContainmentException(ErrorCodes.ExecutableNotFound, $"'{path}' does not exist.", missing);
        }
        catch (IOException unavailable)
        {
            throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{path}' could not be opened for reading with writers and deleters excluded.", unavailable);
        }
        finally
        {
            file?.Dispose();
        }
    }
    /// <summary>The file id as 32 lower-case hex digits.</summary>
    public string FileIdHex => FileId.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public void Dispose() => _handle.Dispose();

    private static string[] Candidates(string executable, IReadOnlyList<string> searchDirectories)
    {
        if (string.IsNullOrWhiteSpace(executable) || executable.Contains('\0', StringComparison.Ordinal))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, "A launch must name an executable.");
        }

        if (executable.AsSpan().IndexOfAny('\\', '/', ':') >= 0)
        {
            return System.IO.Path.IsPathFullyQualified(executable) && executable.Length > 2 && executable[1] == ':'
                ? [System.IO.Path.GetFullPath(executable)]
                : throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"'{executable}' is neither a bare file name nor a full path on a drive; relative paths are never resolved.");
        }

        string name = System.IO.Path.HasExtension(executable) ? executable : executable + ".exe";
        return [.. searchDirectories.Select(directory => System.IO.Path.Combine(directory, name))];
    }

    /// <summary>Opens the file by walking its path from the drive root without following a link, then hashes it. Null when it does not exist.</summary>
    private static PinnedExecutable? TryPin(string path, string? forbiddenRoot)
    {
        AbsolutePath.Outcome outcome = AbsolutePath.Open(path, FILE_ACCESS_RIGHTS.FILE_GENERIC_READ, FILE_SHARE_MODE.FILE_SHARE_READ, directory: false, out SafeFileHandle? file);
        try
        {
            switch (outcome)
            {
                case AbsolutePath.Outcome.NotFound:
                    return null;
                case AbsolutePath.Outcome.ReparsePoint:
                    throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{path}' is a link or is reached through one; an executable is never reached through a link.");
                case AbsolutePath.Outcome.Unavailable:
                    throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{path}' could not be opened for reading with writers and deleters excluded.");
            }

            string finalPath = NtFile.FinalPath(file);
            if (forbiddenRoot is not null && finalPath.StartsWith(forbiddenRoot + @"\", StringComparison.OrdinalIgnoreCase))
            {
                throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{finalPath}' is inside the workspace; a read-only tier does not execute workspace files.");
            }

            // §7.8 step 1 (revision 13, row S-P2-25): the file id and size are read from the pinned handle, and the
            // size must be the number of bytes hashed.
            (ulong volumeSerial, UInt128 fileId, long size) = Identify(file, finalPath);
            (Sha256Digest digest, long hashed) = Hash(file);
            if (hashed != size)
            {
                throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{finalPath}' is {size} bytes long, but {hashed} bytes of it were hashed.");
            }

            var pinned = new PinnedExecutable(file, finalPath, digest, volumeSerial, fileId, size);
            file = null;
            return pinned;
        }
        finally
        {
            file?.Dispose();
        }
    }

    /// <summary>The volume serial, file id and size of the pinned file; a file that cannot tell them is refused.</summary>
    private static (ulong VolumeSerial, UInt128 FileId, long Size) Identify(SafeFileHandle file, string path)
    {
        try
        {
            (ulong volumeSerial, UInt128 fileId) = NtFile.Identity(file);
            return (volumeSerial, fileId, NtFile.Standard(file).Length);
        }
        catch (WorkspacePathException error)
        {
            throw new ContainmentException(ErrorCodes.ExecutableRefused, $"The file id or the size of '{path}' could not be read.", error);
        }
    }

    private static (Sha256Digest Digest, long Bytes) Hash(SafeFileHandle file)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        long offset = 0;
        while (true)
        {
            int read = RandomAccess.Read(file, buffer, offset);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
            offset += read;
        }

        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);
        return (new Sha256Digest(digest), offset);
    }
}
