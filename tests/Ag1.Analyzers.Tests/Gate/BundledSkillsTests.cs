using System.Text.Json;
using Ag1.Domain.Ports;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The bundled skills in the payload (skills of 2026-12-10): every folder under the repository's <c>skills</c> is copied whole, nested
/// folders and all, into the installation's <c>skills</c>, what was there before is replaced, and the payload's manifest names each file.
/// </summary>
public sealed class BundledSkillsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-bundled-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Every_skill_folder_is_copied_whole_into_the_installation_and_named_by_the_payloads_manifest()
    {
        string repository = Path.Combine(_root, "repo");
        Write(repository, "skills/code-to-video/SKILL.md", "---\nname: code-to-video\ndescription: Makes a film.\n---\nBody.\n");
        Write(repository, "skills/code-to-video/starter/film/kit/scene.mjs", "export {};\n");
        Write(repository, "skills/code-to-video/selftest/run.mjs", "// maintainers\n");
        string install = Path.Combine(_root, "install");
        Write(install, "ag1s.exe", "client");
        Write(install, "skills/old-skill/SKILL.md", "gone\n");

        int copied = BundledSkills.Copy(repository, install);
        string payload = Path.Combine(_root, "payload");
        Assert.Empty(ReleasePackage.Assemble([install], payload, new TestIdSource()));
        ReleasePackage.WriteManifest(payload);

        Assert.Equal(1, copied);
        Assert.False(Directory.Exists(Path.Combine(install, "skills", "old-skill")));
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(payload, ReleasePackage.ManifestFile)));
        Assert.Equal(
            ["ag1s.exe", "skills/code-to-video/SKILL.md", "skills/code-to-video/selftest/run.mjs", "skills/code-to-video/starter/film/kit/scene.mjs"],
            manifest.RootElement.EnumerateObject().Select(static entry => entry.Name),
            StringComparer.Ordinal);
    }

    [Fact]
    public void A_repository_without_skills_ships_none()
    {
        string install = Path.Combine(_root, "install");
        Write(install, "skills/old-skill/SKILL.md", "gone\n");

        Assert.Equal(0, BundledSkills.Copy(Path.Combine(_root, "empty"), install));
        Assert.False(Directory.Exists(Path.Combine(install, "skills")));
    }

    private sealed class TestIdSource : IIdSource
    {
        private UInt128 _next;

        public UInt128 Next() => ++_next;
    }

    private static void Write(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
