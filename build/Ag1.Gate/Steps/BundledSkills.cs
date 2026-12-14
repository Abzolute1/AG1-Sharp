namespace Ag1.Gate.Steps;

/// <summary>
/// The skills AG1 ships (skills of 2026-12-10): every folder under the repository's <c>skills</c> is a bundled skill, copied whole into the
/// installation's <c>skills</c>, so that the payload's <c>manifest.json</c> names each of its files by its SHA-256 and the install's own
/// verification covers them. The Host serves a bundled skill only while its folder is exactly what the manifest names.
/// </summary>
internal static class BundledSkills
{
    /// <summary>The folder of the repository, and of an installation, that holds the bundled skills.</summary>
    public const string Folder = "skills";

    /// <summary>Replaces <paramref name="install"/>'s bundled skills with those of <paramref name="repositoryRoot"/>; returns how many there are.</summary>
    public static int Copy(string repositoryRoot, string install)
    {
        string source = Path.Combine(repositoryRoot, Folder);
        string target = Path.Combine(install, Folder);
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        if (!Directory.Exists(source))
        {
            return 0;
        }

        string[] skills = Directory.GetDirectories(source);
        foreach (string file in skills.SelectMany(static skill => Directory.EnumerateFiles(skill, "*", SearchOption.AllDirectories)))
        {
            string to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return skills.Length;
    }
}
