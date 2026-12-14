using Ag1.Domain.Containment;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

[assembly: AssemblyFixture(typeof(ProbeToolchain))]

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// Makes the probe executable readable from inside a container for the whole test run. The probe was published
/// into this test's output folder, which is under the user's profile and therefore invisible to a container
/// until the toolchain capability is granted on it. One fixture for the assembly, because the entry lives on a
/// directory every test class shares; it is removed again when the run ends. In the gate's G6 step the probe is the
/// file G7 published instead (plan revision 13, row S-P2-12), named by <see cref="PublishedProbeVariable"/>, and
/// the entry goes on that file's folder.
/// </summary>
public sealed class ProbeToolchain : IDisposable
{
    /// <summary>The variable through which the gate names the probe file G7 published.</summary>
    public const string PublishedProbeVariable = "AG1S_PROBE_PATH";

    private readonly string _sid = CapabilitySids.Derive(CapabilityNames.Toolchain);
    private readonly string _granted;
    private readonly bool _added;

    public ProbeToolchain()
    {
        Assert.True(File.Exists(ProbePath), $"The probe was not published to '{ProbePath}'; build the test project.");
        _granted = Path.GetDirectoryName(ProbePath)!;
        _added = !DirectoryAcl.HasEntry(_granted, _sid);
        if (_added)
        {
            TestManifest.Granting(_granted, [_sid], DirectoryAcl.ReadSddl(_granted));
            DirectoryAcl.Grant(_granted, (_sid, DirectoryAcl.ReadAndExecute));
        }
    }

    /// <summary>The folder the build published the probe and the tool host to.</summary>
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "probe");

    /// <summary>The probe executable: the one the gate names, or else the build's copy.</summary>
    public static string ProbePath =>
        Environment.GetEnvironmentVariable(PublishedProbeVariable) is { Length: > 0 } published ? Path.GetFullPath(published) : Path.Combine(Directory, "ag1s-probe.exe");

    public void Dispose()
    {
        if (_added)
        {
            DirectoryAcl.Remove(_granted, _sid);
            TestManifest.Revoked(_granted, [_sid]);
        }
    }
}
