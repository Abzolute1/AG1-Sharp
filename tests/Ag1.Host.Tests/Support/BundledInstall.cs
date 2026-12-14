using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Testing;

namespace Ag1.Host.Tests.Support;

/// <summary>An installation's bundled skills for a test (skills of 2026-12-10): folders under <c>skills</c> and the manifest that names them.</summary>
internal static class BundledInstall
{
    /// <summary>
    /// An installation holding the skill folders <paramref name="sources"/>, by default the fixture of the bundled skill's shape, and its
    /// manifest as the packaging gate writes it; returns its <c>skills</c>.
    /// </summary>
    public static string Of(string install, params string[] sources)
    {
        var manifest = new StringBuilder("{\n");
        string[] folders = sources.Length == 0 ? [RepositoryPaths.Fixture("bundled", "skills", "code-to-video")] : sources;
        foreach ((string source, string file) in folders.SelectMany(static source => Directory.GetFiles(source, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (source, file))))
        {
            string relative = "skills/" + Path.GetFileName(source) + "/" + Path.GetRelativePath(source, file).Replace('\\', '/');
            string to = Path.Combine(install, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
            manifest.Append(CultureInfo.InvariantCulture, $"  \"{relative}\": \"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))}\",\n");
        }

        File.WriteAllText(Path.Combine(install, "manifest.json"), manifest.ToString().TrimEnd(',', '\n') + "\n}\n");
        return Path.Combine(install, "skills");
    }
}
