using Ag1.Testing;

namespace Ag1.Cli.Tests.Support;

/// <summary>The sample repository of <c>fixtures/workspaces/p3-sample</c>, copied to where a test can grant it.</summary>
internal static class SampleWorkspace
{
    /// <summary>Copies the sample into <paramref name="directory"/> and returns that directory.</summary>
    public static string CopyTo(string directory)
    {
        string source = RepositoryPaths.Fixture("workspaces", "p3-sample");
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(directory, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return directory;
    }

    /// <summary>Every file below a directory with its content, by relative path: what a test compares before and after.</summary>
    public static SortedDictionary<string, string> Snapshot(string directory)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            files[Path.GetRelativePath(directory, file)] = Convert.ToHexString(File.ReadAllBytes(file));
        }

        return files;
    }
}
