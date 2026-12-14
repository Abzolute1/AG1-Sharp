namespace Ag1.Probe.Tests.Support;

/// <summary>Every test that asserts on the probe matrix shares the one <see cref="MatrixRun"/>.</summary>
[CollectionDefinition(Name)]
public sealed class OneMatrixRun : ICollectionFixture<MatrixRun>
{
    /// <summary>The name of the test collection.</summary>
    public const string Name = "probe matrix";
}
