using Ag1.Domain.Ids;
using Ag1.Host.Skills;
using Ag1.Host.Tests.Support;
using Ag1.Kernel.Skills;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// The first real bundled skill, <c>strengthen-tests</c> (skills of 2026-12-10), as AG1 ships it: listed with its <c>when_to_use</c> folded
/// into the line the model is shown; served with <c>${CLAUDE_SKILL_DIR}</c> made the absolute folder staged for the session, under which
/// the model reads <c>example\</c>; each example file served as shipped (a read of <c>skill:strengthen-tests/example/...</c> or of the staged folder's path asks for it);
/// its maintainers' <c>README.md</c> never served. The Kernel's strength check names it only while it is on the session's shelf, which it
/// leaves once the owner disables it and is never on when it is not installed.
/// </summary>
public sealed class StrengthenTestsSkillTests : IDisposable
{
    private const string Name = "strengthen-tests";

    private readonly string _root = TestManifest.CreateFolder("ag1s-strengthen-");
    private readonly SessionId _session = new(9);

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private static string Shipped => Path.Combine(RepositoryPaths.Root, "skills", Name);

    private SkillLibrary Library(bool installed = true) => SkillLibrary.In(
        Path.Combine(_root, "data"),
        home: null,
        installed ? BundledInstall.Of(Path.Combine(_root, "install"), Shipped) : Path.Combine(_root, "install", "skills"));

    [Fact]
    public void It_is_listed_with_its_when_to_use_and_points_the_model_at_its_example_in_the_staged_folder()
    {
        SkillLibrary library = Library();
        SkillDocument skill = SkillFolderScan.Read(Shipped).Skill!;

        SkillListing listing = Assert.Single(library.Shelves.For(_session).Shelf().Listed);
        SkillLookup found = library.Shelves.For(_session).Look(Name, null);
        SkillText text = SkillText.Serve(found, null, null);

        Assert.Equal((Name, skill.Description + " " + skill.WhenToUse), (listing.Name, listing.Listing));
        Assert.StartsWith("When check {\"kind\":\"strength\"} fails", skill.WhenToUse, StringComparison.Ordinal);
        string staged = Path.Combine(_root, "data", "sessions", _session.ToString(), "skills-staged", Name);
        Assert.Equal(staged, found.Directory);
        Assert.Contains(staged + "\\example\\", text.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("${CLAUDE_SKILL_DIR}", text.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("README.md", found.Files, StringComparer.Ordinal);
        Assert.False(File.Exists(Path.Combine(staged, "README.md")));
        Assert.Equal(SkillLookupState.NoFile, library.Shelves.For(_session).Look(Name, "README.md").State);
    }

    [Fact]
    public void Each_example_file_is_served_as_shipped()
    {
        SkillLibrary library = Library();
        _ = library.Shelves.For(_session).Look(Name, null);

        foreach (string file in Directory.GetFiles(Path.Combine(Shipped, "example"), "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(Shipped, file).Replace('\\', '/');
            SkillLookup served = library.Shelves.For(_session).Look(Name, relative);
            Assert.Equal((SkillLookupState.Served, relative), (served.State, served.File));
            Assert.Equal(File.ReadAllBytes(file), served.Bytes);
        }
    }

    [Fact]
    public void It_is_on_the_shelf_while_installed_and_enabled_and_off_it_when_disabled_or_absent()
    {
        SkillLibrary library = Library();
        Assert.Contains(Name, library.Shelves.For(_session).Shelf().Listed.Select(static skill => skill.Name), StringComparer.Ordinal);

        library.Disable(Name);
        Assert.DoesNotContain(Name, library.Shelves.For(_session).Shelf().Skills.Select(static skill => skill.Name), StringComparer.Ordinal);

        Assert.Empty(Library(installed: false).Shelves.For(_session).Shelf().Skills);
    }
}
