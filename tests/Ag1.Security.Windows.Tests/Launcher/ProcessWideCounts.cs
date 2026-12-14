namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Runs on their own, after the parallel test classes, the tests that count something of the whole test process, such as its
/// open handles. While other test classes run beside them, those classes' own handles come and go in the same count (seen
/// 2026-12-03: 60 handles more after fifty launches in the suite, 0 to 9 alone).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWideCounts
{
    public const string Name = "Process-wide counts";
}
