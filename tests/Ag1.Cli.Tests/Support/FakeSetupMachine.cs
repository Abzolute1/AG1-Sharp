using Ag1.Cli.Setup;

namespace Ag1.Cli.Tests.Support;

/// <summary>
/// The user's machine for <c>ag1s setup</c>'s tests (plan revision 123, H2): real folders under a temporary root, and the
/// registry's <c>PATH</c> and uninstall entry kept in memory, so no test touches the real user's settings. "Running" the
/// installed desktop with <c>--setup-shortcut</c> writes the shortcut file, as the desktop does.
/// </summary>
internal sealed class FakeSetupMachine : ISetupMachine, IDisposable
{
    public bool Isolated => false;

    /// <summary>The directories given the toolchain capability's entry.</summary>
    public List<string> Contained { get; } = [];

    public void AllowContained(string directory) => Contained.Add(directory);

    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-setup-test-").FullName;

    public FakeSetupMachine()
    {
        PayloadDirectory = Directory.CreateDirectory(Path.Combine(_root, "release")).FullName;
        ProcessPath = Path.Combine(PayloadDirectory, "ag1s.exe");
    }

    public int OsBuild { get; set; } = 26100;

    public string LocalApplicationData => Path.Combine(_root, "Local");

    public string RoamingApplicationData => Path.Combine(_root, "Roaming");

    public string PayloadDirectory { get; set; }

    public string ProcessPath { get; set; }

    public string? UserPath { get; set; } = @"C:\Tools;%USERPROFILE%\bin";

    public Dictionary<string, object>? Entry { get; private set; }

    public List<(string Executable, IReadOnlyList<string> Arguments)> Runs { get; } = [];

    public int ShortcutExitCode { get; set; }

    public List<(string Path, string Directory)> DeletedWhenExited { get; } = [];

    public string? ReadUserPath() => UserPath;

    public void WriteUserPath(string value) => UserPath = value;

    public bool UninstallEntryExists() => Entry is not null;

    public void WriteUninstallEntry(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, int> numbers)
    {
        Entry = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach ((string name, string value) in strings)
        {
            Entry[name] = value;
        }

        foreach ((string name, int value) in numbers)
        {
            Entry[name] = value;
        }
    }

    public bool DeleteUninstallEntry()
    {
        bool existed = Entry is not null;
        Entry = null;
        return existed;
    }

    public async Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        Runs.Add((executable, arguments));
        if (arguments is ["--setup-shortcut", string shortcut] && ShortcutExitCode == 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcut)!);
            await File.WriteAllTextAsync(shortcut, "shortcut to " + executable, cancellationToken);
        }

        return arguments is ["--setup-shortcut", _] ? ShortcutExitCode : 0;
    }

    public void DeleteWhenExited(string path, string directory) => DeletedWhenExited.Add((path, directory));

    /// <summary>The programs the fake says run from the installation.</summary>
    public List<string> Running { get; } = [];

    public IReadOnlyList<string> RunningFrom(string directory) => Running;

    /// <summary>Writes a release into <see cref="PayloadDirectory"/>: the files given, and a manifest of them unless told not to.</summary>
    public void Release(IReadOnlyDictionary<string, string> files, bool manifest = true)
    {
        foreach ((string relative, string content) in files)
        {
            string file = Path.Combine(PayloadDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        if (manifest)
        {
            string entries = string.Join(",", files.Keys.Order(StringComparer.Ordinal).Select(relative => "\"" + relative + "\":\"" + PayloadManifest.Hash(Path.Combine(PayloadDirectory, relative)) + "\""));
            File.WriteAllText(Path.Combine(PayloadDirectory, SetupLayout.ManifestFile), "{" + entries + "}");
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Left to the system's temporary folder.
        }
    }
}
