namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>A folder of the test's own, removed with everything in it when the test ends.</summary>
internal sealed class TestFolder : IDisposable
{
    /// <summary>Its path.</summary>
    public string Path { get; } = Directory.CreateTempSubdirectory("ag1s-catalog-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
