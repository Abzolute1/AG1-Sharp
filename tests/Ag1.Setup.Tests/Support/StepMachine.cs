using Ag1.Cli.Setup;
using Ag1.Cli.Tests.Support;

namespace Ag1.Setup.Tests.Support;

/// <summary>
/// The setup tests' fake machine, failing at one step on request: the contained tools' entry, the user's PATH or the uninstall entry
/// throws as Windows would refuse it. Everything else is the fake's.
/// </summary>
internal sealed class StepMachine(FakeSetupMachine inner) : ISetupMachine
{
    /// <summary>The step whose write is refused, or null.</summary>
    public SetupStep? Refuse { get; set; }

    public bool Isolated => inner.Isolated;

    public int OsBuild => inner.OsBuild;

    public string LocalApplicationData => inner.LocalApplicationData;

    public string RoamingApplicationData => inner.RoamingApplicationData;

    public string PayloadDirectory => inner.PayloadDirectory;

    public string ProcessPath => inner.ProcessPath;

    public void AllowContained(string directory)
    {
        Refused(SetupStep.AllowContained);
        inner.AllowContained(directory);
    }

    public string? ReadUserPath() => inner.ReadUserPath();

    public void WriteUserPath(string value)
    {
        Refused(SetupStep.AddToPath);
        inner.WriteUserPath(value);
    }

    public bool UninstallEntryExists() => inner.UninstallEntryExists();

    public void WriteUninstallEntry(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, int> numbers)
    {
        Refused(SetupStep.RegisterApp);
        inner.WriteUninstallEntry(strings, numbers);
    }

    public bool DeleteUninstallEntry() => inner.DeleteUninstallEntry();

    public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken) => inner.RunAsync(executable, arguments, cancellationToken);

    public void DeleteWhenExited(string path, string directory) => inner.DeleteWhenExited(path, directory);

    public IReadOnlyList<string> RunningFrom(string directory) => inner.RunningFrom(directory);

    private void Refused(SetupStep step)
    {
        if (Refuse == step)
        {
            throw new UnauthorizedAccessException("Access to the registry key 'HKEY_CURRENT_USER\\Environment' is denied.");
        }
    }
}
