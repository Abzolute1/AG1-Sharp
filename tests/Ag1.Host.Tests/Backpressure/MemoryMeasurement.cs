namespace Ag1.Host.Tests.Backpressure;

/// <summary>Tests that measure this process's memory run alone, so that what they measure is their own.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryMeasurement
{
    public const string Name = "memory";
}
