namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Runs the tests that hold inheritable handles on their own, after the parallel test classes of this assembly. While
/// such a test holds one, any other test of the same process that starts a program the ordinary way
/// (<c>Process.Start</c>, which inherits every inheritable handle of the process) would carry it into that program, and
/// the pipe the test watches would keep a second end that is not the launcher's doing (seen on 2026-11-18 under a run of
/// every test project at once). The product starts no program that way: every launch that inherits names its handles
/// in a list (<c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c>), and every other passes no inheritance at all.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class InheritableHandles
{
    public const string Name = "Inheritable handles";
}
