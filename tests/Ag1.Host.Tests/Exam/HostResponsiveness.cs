namespace Ag1.Host.Tests.Exam;

/// <summary>Keep the idle calibration and the measured load on the same machine without unrelated concurrent tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HostResponsiveness
{
    public const string Name = "Host responsiveness";
}
