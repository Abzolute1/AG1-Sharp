using System.IO.Compression;
using System.Text.Json;
using Ag1.Domain.Ports;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The release package's payload, manifest and zip (P8.4 contract 6; plan revision 126, design notes H6):
/// every file of the sources once, a path two sources give with other bytes refused, the manifest of every file but itself in the
/// form <c>ag1s setup install</c> verifies, and the zip holding exactly the payload.
/// </summary>
public sealed class ReleasePackageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-release-test-").FullName;
    private readonly IIdSource _ids = new TestIdSource();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void The_payload_holds_every_source_file_once_and_its_manifest_names_each_by_its_hash()
    {
        string install = Write("install", ("ag1s.exe", "client"), ("contained/ag1s-toolhost.exe", "tool host"), ("e_sqlite3.dll", "sqlite"));
        string desktop = Write("desktop", ("ag1s-desktop.exe", "desktop"), ("e_sqlite3.dll", "sqlite"), ("manifest.json", "an old one"));
        string payload = Path.Combine(_root, "payload");

        Assert.Empty(ReleasePackage.Assemble([install, desktop], payload, _ids));
        ReleasePackage.WriteManifest(payload);

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(payload, ReleasePackage.ManifestFile)));
        Assert.Equal(
            ["ag1s-desktop.exe", "ag1s.exe", "contained/ag1s-toolhost.exe", "e_sqlite3.dll"],
            manifest.RootElement.EnumerateObject().Select(static entry => entry.Name),
            StringComparer.Ordinal);
        Assert.All(manifest.RootElement.EnumerateObject(), entry => Assert.Equal(ReleasePackage.Hash(Path.Combine(payload, entry.Name)), entry.Value.GetString()));
        Assert.All(manifest.RootElement.EnumerateObject(), static entry => Assert.Matches("^[0-9a-f]{64}$", entry.Value.GetString()!));

        string zip = Path.Combine(_root, "ag1s-0.1.0-win-x64.zip");
        ReleasePackage.Zip(payload, zip);
        using ZipArchive archive = ZipFile.OpenRead(zip);
        Assert.Equal(
            ["ag1s-desktop.exe", "ag1s.exe", "contained/ag1s-toolhost.exe", "e_sqlite3.dll", "manifest.json"],
            archive.Entries.Select(static entry => entry.FullName.Replace('\\', '/')).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public void The_package_builds_setup_and_carries_ag1s_setup_at_its_top()
    {
        Assert.Contains("ag1s-setup.exe", ReleasePackage.RequiredFiles, StringComparer.Ordinal);
        Assert.Contains(Ag1.Gate.PackageCommand.Steps(), static step => string.Equals(step.Title, "build ag1s-setup", StringComparison.Ordinal));
        Assert.Equal(ReleasePackageStep.SetupOutput, ReleasePackageStep.DesktopOutput.Replace("Ag1.Desktop", "Ag1.Installer", StringComparison.Ordinal));
    }

    [Fact]
    public void Debug_symbols_and_api_documentation_are_left_out_and_other_xml_is_kept()
    {
        string install = Write("install", ("Ag1.Domain.dll", "code"), ("Ag1.Domain.pdb", "symbols"), ("Ag1.Domain.xml", "api docs"), ("settings.xml", "kept"));
        string desktop = Write("desktop", ("Ag1.Domain.pdb", "other symbols"));
        string payload = Path.Combine(_root, "payload");

        Assert.Empty(ReleasePackage.Assemble([install, desktop], payload, _ids));

        Assert.Equal(["Ag1.Domain.dll", "settings.xml"], Directory.EnumerateFiles(payload).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public void A_path_two_sources_give_with_other_bytes_is_a_conflict()
    {
        string install = Write("install", ("e_sqlite3.dll", "one build"));
        string desktop = Write("desktop", ("e_sqlite3.dll", "another build"));

        IReadOnlyList<string> conflicts = ReleasePackage.Assemble([install, desktop], Path.Combine(_root, "payload"), _ids);

        Assert.Equal(["e_sqlite3.dll differs between the sources"], conflicts);
    }

    [Fact]
    public void A_source_conflict_leaves_the_previous_payload_untouched()
    {
        string payload = Write("payload", ("ag1s.exe", "known-good"), (ReleasePackage.ManifestFile, "known-good-manifest"));
        string install = Write("install", ("e_sqlite3.dll", "one build"));
        string desktop = Write("desktop", ("e_sqlite3.dll", "another build"));

        IReadOnlyList<string> conflicts = ReleasePackage.Assemble([install, desktop], payload, _ids);

        Assert.Equal(["e_sqlite3.dll differs between the sources"], conflicts);
        Assert.Equal("known-good", File.ReadAllText(Path.Combine(payload, "ag1s.exe")));
        Assert.Equal("known-good-manifest", File.ReadAllText(Path.Combine(payload, ReleasePackage.ManifestFile)));
        Assert.Empty(Directory.EnumerateDirectories(_root, "payload.staging-*"));
    }

    private string Write(string name, params (string Relative, string Content)[] files)
    {
        string directory = Path.Combine(_root, name);
        foreach ((string relative, string content) in files)
        {
            string file = Path.Combine(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        return directory;
    }

    private sealed class TestIdSource : IIdSource
    {
        private UInt128 _next;

        public UInt128 Next() => ++_next;
    }
}
