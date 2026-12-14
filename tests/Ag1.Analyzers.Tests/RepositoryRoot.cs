namespace Ag1.Analyzers.Tests;

/// <summary>Finds the repository this test binary was built from.</summary>
internal static class RepositoryRoot
{
    private static readonly Lazy<string> Found = new(Find);

    /// <summary>The directory that contains <c>Ag1.slnx</c>.</summary>
    public static string Path => Found.Value;

    private static string Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "Ag1.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Ag1.slnx was not found above the test binary.");
    }
}
