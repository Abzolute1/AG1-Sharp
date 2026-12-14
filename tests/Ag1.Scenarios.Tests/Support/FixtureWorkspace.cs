using Ag1.Testing.Tools;

namespace Ag1.Scenarios.Tests.Support;

/// <summary>The scenarios' fixture workspace, <c>fixtures/workspaces/p4-goal</c> (plan revision 53, V4), as the scripted tool host's files.</summary>
internal static class FixtureWorkspace
{
    /// <summary>Puts every file of the fixture into <paramref name="tools"/>, by its path with forward slashes.</summary>
    public static void Load(ScriptedToolHost tools)
    {
        string root = Path.Combine(RepositoryRoot(), "fixtures", "workspaces", "p4-goal");
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            tools.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Ag1.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root, which holds Ag1.slnx, is not above the test's directory.");
    }
}
