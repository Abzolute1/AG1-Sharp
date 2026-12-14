using System.Text;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// A machine inside one folder, for the setup window's pictures: the two application data folders are <c>Local</c> and <c>Roaming</c>
/// under it, the release is <c>release</c>, and what the user's machine would keep in the registry is kept in <c>registry\</c> as
/// plain files the rig reads (the <c>PATH</c>, the uninstall entry, the folders given to the toolchain capability). "Running" the
/// desktop to make its shortcut writes the shortcut's file, as the fake of <c>ag1s setup</c>'s tests does. Nothing outside the folder
/// is read or written, and no process is started.
/// </summary>
internal sealed class SandboxSetupMachine(SetupSandbox sandbox) : ISetupMachine
{
    private const string OriginalPath = @"C:\Tools;%USERPROFILE%\bin";

    private string Registry => Path.Combine(sandbox.Root, "registry");

    private string PathFile => Path.Combine(Registry, "path.txt");

    private string EntryFile => Path.Combine(Registry, "uninstall.txt");

    private string ContainedFile => Path.Combine(Registry, "contained.txt");

    public bool Isolated => true;

    public int OsBuild => string.Equals(sandbox.Fail, "windows", StringComparison.Ordinal) ? 22621 : Environment.OSVersion.Version.Build;

    public string LocalApplicationData => Path.Combine(sandbox.Root, "Local");

    public string RoamingApplicationData => Path.Combine(sandbox.Root, "Roaming");

    public string PayloadDirectory => sandbox.Release;

    public string ProcessPath => Path.Combine(sandbox.Release, "ag1s-setup.exe");

    public void AllowContained(string directory) => Append(ContainedFile, directory + "\n");

    public string? ReadUserPath() => File.Exists(PathFile) ? File.ReadAllText(PathFile) : OriginalPath;

    public void WriteUserPath(string value)
    {
        Directory.CreateDirectory(Registry);
        File.WriteAllText(PathFile, value);
    }

    public bool UninstallEntryExists() => File.Exists(EntryFile);

    public void WriteUninstallEntry(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, int> numbers)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(numbers);
        var entry = new StringBuilder();
        foreach ((string name, string value) in strings.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            entry.Append(name).Append('=').Append(value).Append('\n');
        }

        foreach ((string name, int value) in numbers.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            entry.Append(name).Append('=').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        }

        Directory.CreateDirectory(Registry);
        File.WriteAllText(EntryFile, entry.ToString());
    }

    public bool DeleteUninstallEntry()
    {
        bool existed = File.Exists(EntryFile);
        File.Delete(EntryFile);
        return existed;
    }

    public async Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments is not ["--setup-shortcut", string shortcut])
        {
            return 0;
        }

        if (string.Equals(sandbox.Fail, "shortcut", StringComparison.Ordinal))
        {
            return 1;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(shortcut)!);
        await File.WriteAllTextAsync(shortcut, "shortcut to " + executable, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>The programs the rig says run from the installation: the lines of <c>registry\running.txt</c>, which it writes.</summary>
    public IReadOnlyList<string> RunningFrom(string directory)
    {
        string file = Path.Combine(Registry, "running.txt");
        return File.Exists(file) ? [.. File.ReadAllLines(file).Where(static line => line.Length > 0)] : [];
    }

    public void DeleteWhenExited(string path, string directory) => Append(Path.Combine(Registry, "delete-when-exited.txt"), path + "\n");

    private void Append(string file, string text)
    {
        Directory.CreateDirectory(Registry);
        File.AppendAllText(file, text);
    }
}
