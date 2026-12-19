using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>An installed Qwen Image bundle. The small profile file points at shared models, never a command line.</summary>
public sealed class QwenImageBundle : IDisposable
{
    /// <summary>The optional single-line file in the profile's desktop folder.</summary>
    public const string Location = "qwen-image-2.1-turbo.path";
    private const string Missing = "Check the Qwen Image 2.1 Turbo installation on this PC. AG1 couldn’t verify its files.";
    private readonly List<FileStream> _holds = [];
    private readonly string _root;
    private bool _disposed;

    private QwenImageBundle(string root) => _root = root;

    /// <summary>Finding the setting never reads the models or starts a program.</summary>
    public static bool Configured(string desktop) => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64
        && File.Exists(Path.Combine(desktop, Location));

    /// <summary>Verifies files before each launch on a worker. Cancellation also releases any open files.</summary>
    public static Task<QwenImageBundle> VerifyAsync(string desktop, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(desktop);
        return Task.Run(() =>
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string path = Path.Combine(desktop, Location);
            var file = new FileInfo(path);
            if (!Configured(desktop) || file.Length is < 1 or > 4096 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException(Missing);
            }

            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is < 1 or > 4096)
            {
                throw new InvalidDataException(Missing);
            }

            using var reader = new StreamReader(input);
            string root = Resolve(local, reader.ReadToEnd().Trim());
            return Open(root, QwenImageManifest.Files, cancellationToken);
        }, cancellationToken);
    }

    internal static string Resolve(string local, string input)
    {
        if (!Path.IsPathFullyQualified(input) || input.StartsWith(@"\\", StringComparison.Ordinal)
            || input.AsSpan(2).Contains(':') || input.Any(char.IsControl) || input.Contains('"', StringComparison.Ordinal) || input.Contains(';', StringComparison.Ordinal))
        {
            throw new InvalidDataException(Missing);
        }

        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(local));
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        if (!root.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(Missing);
        }

        for (string? current = root; current is not null && current.Length > home.Length; current = Path.GetDirectoryName(current))
        {
            CheckDirectory(current);
        }

        return root;
    }

    private static void CheckDirectory(string folder)
    {
        if ((File.GetAttributes(folder) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
        {
            throw new InvalidDataException(Missing);
        }
    }

    internal static QwenImageBundle Open(string root, IReadOnlyList<QwenImageManifest.Entry> entries, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckDirectory(root);
        CheckDirectory(Path.Combine(root, "models"));
        string bin = Path.Combine(root, "bin");
        CheckDirectory(bin);
        var allowed = entries.Select(entry => Path.GetFullPath(entry.File, root)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.EnumerateFileSystemEntries(bin).Any(path => !allowed.Contains(path)))
        {
            throw new InvalidDataException(Missing);
        }

        var bundle = new QwenImageBundle(root);
        try
        {
            byte[] buffer = new byte[1024 * 1024];
            foreach (QwenImageManifest.Entry entry in entries)
            {
                bundle.Verify(entry, buffer, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.EnumerateFileSystemEntries(bin).Any(path => !allowed.Contains(path)))
            {
                throw new InvalidDataException(Missing);
            }

            // Keep the process out of the verified DLL folder and the user's workspace.
            string session = Directory.CreateDirectory(bundle.WorkingDirectory).FullName;
            CheckDirectory(session);
            if (Directory.EnumerateFileSystemEntries(session).Any())
            {
                throw new InvalidDataException(Missing);
            }

            return bundle;
        }
        catch
        {
            bundle.Dispose();
            throw;
        }
    }

    private void Verify(QwenImageManifest.Entry entry, byte[] buffer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Path.Combine(_root, entry.File);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException(Missing);
        }

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
        _holds.Add(file);
        if (file.Length != entry.Length)
        {
            throw new InvalidDataException(Missing);
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int count;
        while ((count = file.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
        }

        if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), entry.Sha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(Missing);
        }
    }

    /// <summary>The only executable AG1 will consider for the installed image engine.</summary>
    public string Executable => Path.Combine(_root, "bin", "sd-server.exe");

    /// <summary>Empty work folder for this engine, separate from its executable and libraries.</summary>
    public string WorkingDirectory => Path.Combine(_root, "session");

    /// <summary>Both the program and model paths are absolute and verified. No shell interprets this line.</summary>
    public string CommandLine(int port)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        if (_holds.Count != QwenImageManifest.Files.Count)
        {
            throw new InvalidDataException(Missing);
        }

        var line = new StringBuilder().Append('"').Append(Executable).Append("\" --listen-ip 127.0.0.1 --listen-port ")
            .Append(port.ToString(CultureInfo.InvariantCulture))
            .Append(" --max-pending-jobs 1 --autodl off --completed-ttl-seconds 20 --no-media-view --disable-image-metadata")
            .Append(" --backend cpu --max-ram 5 --mmap --threads 6 --sigmas qwen-image-2.1-turbo --steps 8 --cfg-scale 1.0 --sampling-method euler --vae-tiling");
        foreach (QwenImageManifest.Entry file in QwenImageManifest.Files)
        {
            if (file.Option is { } option)
            {
                line.Append(' ').Append(option).Append(" \"").Append(Path.GetFullPath(file.File, _root)).Append('"');
            }
        }

        return line.ToString();
    }

    /// <summary>Keep the installation locked against writes until the process stops.</summary>
    public void Dispose()
    {
        foreach (FileStream hold in _holds)
        {
            hold.Dispose();
        }

        _holds.Clear();
        _disposed = true;
    }
}
