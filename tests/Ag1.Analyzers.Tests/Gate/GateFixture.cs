using Ag1.Gate;
using Ag1.Testing.Manifest;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>A throwaway repository root and the pieces needed to run a gate inside it.</summary>
internal sealed class GateFixture : IDisposable
{
    public GateFixture()
    {
        Root = TestManifest.CreateFolder("ag1s-gate-");
        Process = new ChildProcess(ChildEnvironment.Build(ChildEnvironment.Current(), Root), Root);
    }

    public string Root { get; }

    public ChildProcess Process { get; }

    public StringWriter Log { get; } = new();

    public GateContext NewContext(string phase = "P1", bool release = false) => new(Root, phase, release, Process);

    public GateRunner NewRunner(PhaseRegistry registry) => new(registry, (phase, release) => NewContext(phase, release), Log);

    public string Write(string relativePath, string content)
    {
        string path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        Log.Dispose();
        TestManifest.DeleteFolder(Root);
    }
}
