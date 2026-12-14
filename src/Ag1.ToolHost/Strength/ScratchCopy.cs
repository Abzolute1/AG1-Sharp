using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Revision;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// The copy of the project a strength check changes (2026-12-10): in the container's own temporary folder, every file the source revision
/// counts, so neither <c>node_modules</c>, <c>.git</c> nor what the ignore rules leave out, and no link followed. The project's
/// dependencies are made reachable from the copy without copying them where the container allows it: each <c>node_modules</c> beside a copied
/// <c>package.json</c> becomes a directory junction to the workspace's, made by the pinned <c>cmd</c>'s <c>mklink /J</c>; where that fails it
/// is copied. The workspace itself is only read. Disposing removes the junctions first, then the copy.
/// </summary>
internal sealed class ScratchCopy : IDisposable
{
    /// <summary>The most files of dependencies copied when a junction cannot be made.</summary>
    public const int MaxDependencyFiles = 200_000;

    private readonly List<string> _links = [];

    private ScratchCopy(string root) => Root = root;

    /// <summary>The copy's folder.</summary>
    public string Root { get; }

    /// <summary>The files copied, relative to the root with <c>/</c>, in the order the source revision sorts them.</summary>
    public IReadOnlyList<string> Files { get; private set; } = [];

    /// <summary>SHA-256 over one line per copied file, <c>path NUL sha256 LF</c>: the content revision of what was copied.</summary>
    public byte[] Digest { get; private set; } = [];

    /// <summary>How the dependencies were made reachable, in words, for the report.</summary>
    public List<string> Dependencies { get; } = [];

    /// <summary>Copies the workspace's counted files into a new folder of this process's temporary folder.</summary>
    public static async Task<ScratchCopy> CreateAsync(WorkspaceHandle workspace, CancellationToken cancellationToken)
    {
        var copy = new ScratchCopy(Path.Combine(Path.GetTempPath(), "ag1s-s" + RandomNumberGenerator.GetHexString(8, lowercase: true)));
        try
        {
            Directory.CreateDirectory(copy.Root);
            IgnoreRules rules = await IgnoreRules.ReadAsync(workspace, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<WalkedSource> files = SourceWalk.Files(workspace, rules, SourceLimits.Contract, content: true, cancellationToken);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (WalkedSource file in files)
            {
                string target = copy.PathOf(file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                FileStream source = workspace.OpenRead(file.Path);
                await using (source.ConfigureAwait(false))
                {
                    FileStream written = File.Create(target);
                    await using (written.ConfigureAwait(false))
                    {
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        byte[] buffer = new byte[81_920];
                        int read;
                        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            hash.AppendData(buffer, 0, read);
                            await written.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        }

                        digest.AppendData(Encoding.UTF8.GetBytes(file.Path + "\0" + ExpectedDigest.Hex(new Domain.Primitives.Sha256Digest(hash.GetHashAndReset())) + "\n"));
                    }
                }
            }

            copy.Files = [.. files.Select(static file => file.Path)];
            copy.Digest = digest.GetHashAndReset();
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    /// <summary>The full path in the copy of the workspace path <paramref name="path"/>.</summary>
    public string PathOf(string path) => Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Makes each <c>node_modules</c> beside a copied <c>package.json</c> reachable from the copy: a junction, or a copy. Returns why the
    /// dependencies could not be made reachable; null when they were, or there are none.
    /// </summary>
    public async Task<string?> LinkDependenciesAsync(ToolContext context, InterpreterIdentity? cmd, CancellationToken cancellationToken)
    {
        foreach (string manifest in Files.Where(static file => string.Equals(Path.GetFileName(file), "package.json", StringComparison.OrdinalIgnoreCase)))
        {
            string? folder = manifest.Contains('/', StringComparison.Ordinal) ? manifest[..manifest.LastIndexOf('/')] : null;
            string source = Path.Combine(context.Workspace.DirectoryPath(folder), "node_modules");
            if (!Directory.Exists(source))
            {
                continue;
            }

            string link = Path.Combine(folder is null ? Root : PathOf(folder), "node_modules");
            string named = folder is null ? "node_modules" : folder + "/node_modules";
            string? junction = cmd is null ? "no cmd is pinned" : await JunctionAsync(context, cmd, link, source, cancellationToken).ConfigureAwait(false);
            if (junction is null)
            {
                _links.Add(link);
                Dependencies.Add($"{named}: a directory junction to the workspace's");
                continue;
            }

            try
            {
                int copied = CopyTree(source, link, cancellationToken);
                Dependencies.Add($"{named}: copied, {copied} files (a junction could not be made: {junction})");
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return $"the project's dependencies in {named} could not be reached from a copy: a junction could not be made ({junction}) and copying them failed ({failed.Message})";
            }
        }

        return null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        bool unlinked = true;
        foreach (string link in _links)
        {
            try
            {
                // A junction is removed as a link: what it points to is never entered.
                Directory.Delete(link, recursive: false);
            }
            catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
            {
                unlinked = false;
            }
        }

        if (!unlinked)
        {
            // Left in the container's temporary folder rather than risk a delete that could reach through a link.
            return;
        }

        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            // Left in the container's temporary folder; nothing reads it again.
        }
    }

    /// <summary>Makes <paramref name="link"/> a junction to <paramref name="target"/> with the pinned cmd; null when it is one, otherwise why not.</summary>
    private static async Task<string?> JunctionAsync(ToolContext context, InterpreterIdentity cmd, string link, string target, CancellationToken cancellationToken)
    {
        if ((link + target).Contains('%', StringComparison.Ordinal) || (link + target).Contains('"', StringComparison.Ordinal))
        {
            return "a path holds a character cmd would read";
        }

        using PinnedExecutable shell = Tools.CheckTool.Pin(cmd);
        string line = "\"" + shell.Path + "\" /d /c mklink /J \"" + link + "\" \"" + target + "\"";
        TestRun made = await TestRun.RunAsync(context, shell.Path, line, Path.GetDirectoryName(link)!, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        bool isJunction = Directory.Exists(link) && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint);
        return made.ExitCode == 0 && isJunction ? null : "mklink /J: " + (made.Tail.Trim() is { Length: > 0 } said ? said : "exit code " + made.ExitCode);
    }

    /// <summary>Copies the tree at <paramref name="from"/> to <paramref name="to"/>, links neither followed nor copied; returns how many files.</summary>
    private static int CopyTree(string from, string to, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        Directory.CreateDirectory(to);
        foreach (string directory in Directory.EnumerateDirectories(from, "*", options))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, directory)));
        }

        int count = 0;
        foreach (string file in Directory.EnumerateFiles(from, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++count > MaxDependencyFiles)
            {
                throw new InvalidOperationException($"they hold more than {MaxDependencyFiles} files");
            }

            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }

        return count;
    }
}
