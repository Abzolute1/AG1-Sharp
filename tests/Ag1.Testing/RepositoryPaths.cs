namespace Ag1.Testing;

/// <summary>Locates the repository from a test binary, so fixtures are read in place rather than copied.</summary>
public static class RepositoryPaths
{
    private static readonly Lazy<string> RootDirectory = new(FindRoot);

    /// <summary>The directory that contains <c>Ag1.slnx</c>.</summary>
    public static string Root => RootDirectory.Value;

    /// <summary>The absolute path of a file under <c>fixtures/</c>.</summary>
    public static string Fixture(params string[] parts) => Path.Combine([Root, "fixtures", .. parts]);

    /// <summary>The absolute path of a file or directory under <c>src/</c>.</summary>
    public static string Source(params string[] parts) => Path.Combine([Root, "src", .. parts]);

    private static string FindRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Ag1.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Ag1.slnx was not found above the test binary.");
    }
}
