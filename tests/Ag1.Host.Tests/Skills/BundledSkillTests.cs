using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Skills;
using Ag1.Host.Tests.Support;
using Ag1.Kernel.Skills;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// The skills AG1 ships (skills of 2026-12-10): each folder of the installation's <c>skills</c> is listed with the origin <c>bundled</c>
/// and served without the owner's separate approval while it is exactly what the installation's manifest names; a changed folder is not
/// served and the list says why; the owner can disable and enable it again; a skill of its name in AG1's store wins only once the owner
/// enables that one, and the list says which is served. Every skill the repository ships parses with no problem and no ignored field.
/// </summary>
public sealed class BundledSkillTests : IDisposable
{
    private const string Name = "code-to-video";

    private readonly string _root = TestManifest.CreateFolder("ag1s-bundled-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private string Install => Path.Combine(_root, "install");

    private string Bundled => Path.Combine(Install, "skills");

    private SkillLibrary Library()
    {
        BundledInstall.Of(Install);
        return SkillLibrary.In(Path.Combine(_root, "data"), home: null, Bundled);
    }

    [Fact]
    public void Every_skill_the_repository_ships_and_the_fixture_parse_with_no_problem_and_no_ignored_field()
    {
        string shipped = Path.Combine(RepositoryPaths.Root, "skills");
        IEnumerable<string> folders = (Directory.Exists(shipped) ? Directory.GetDirectories(shipped) : []).Append(RepositoryPaths.Fixture("bundled", "skills", Name));

        Assert.All(folders, static folder =>
        {
            SkillFolder read = SkillFolderScan.Read(folder);
            Assert.Null(read.Problem);
            Assert.Empty(read.Skill!.Notes);
            Assert.Equal(Path.GetFileName(folder), read.Name);
        });
    }

    [Fact]
    public void A_bundled_skill_is_served_as_shipped_with_its_origin_and_can_be_disabled_and_enabled_again()
    {
        SkillLibrary library = Library();

        SkillEntry entry = Assert.Single(library.Scan());
        Assert.Equal((SkillSources.Bundled, SkillMethods.Enabled, "served as AG1 shipped it"), (entry.Source, entry.State, entry.Note));
        Assert.Equal([Name], library.Shelves.Shelf().Skills.Select(static skill => skill.Name), StringComparer.Ordinal);

        library.Disable(Name);
        Assert.Equal(SkillMethods.Disabled, Assert.Single(library.Scan()).State);
        Assert.Empty(library.Shelves.Shelf().Skills);

        library.Enable(Name);
        Assert.Equal(SkillMethods.Enabled, Assert.Single(library.Scan()).State);
    }

    [Fact]
    public void A_bundled_skill_whose_folder_differs_from_the_manifest_is_not_served_and_cannot_be_enabled()
    {
        SkillLibrary library = Library();
        File.AppendAllText(Path.Combine(Bundled, Name, "starter", "film", "kit", "scene.mjs"), "// changed\n");
        File.WriteAllText(Path.Combine(Bundled, Name, "starter", "extra.mjs"), "// added\n");

        SkillEntry entry = Assert.Single(library.Scan());

        Assert.Equal(SkillMethods.Changed, entry.State);
        Assert.Equal(["starter/extra.mjs (added)", "starter/film/kit/scene.mjs (changed)"], entry.Changed!, StringComparer.Ordinal);
        Assert.Equal("its folder is not as AG1 shipped it (starter/extra.mjs (added), starter/film/kit/scene.mjs (changed)); reinstall AG1 to have it again", entry.Note);
        Assert.Empty(library.Shelves.Shelf().Skills);
        Assert.Equal(ErrorCodes.SkillUnusable, Assert.Throws<Ag1Exception>(() => library.Enable(Name)).Code);
    }

    [Fact]
    public void An_installation_without_its_manifest_serves_no_bundled_skill()
    {
        SkillLibrary library = Library();
        File.Delete(Path.Combine(Install, BundledManifest.File));

        SkillEntry entry = Assert.Single(library.Scan());

        Assert.Equal(SkillMethods.Changed, entry.State);
        Assert.StartsWith("AG1's installation has no manifest.json", entry.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_store_skill_of_the_same_name_wins_only_once_the_owner_enables_it_and_the_list_says_which_is_served()
    {
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(RepositoryPaths.Fixture("bundled", "skills", Name)));

        Assert.Equal([(SkillSources.Store, SkillMethods.Disabled), (SkillSources.Bundled, SkillMethods.Enabled)], library.Scan().Select(static entry => (entry.Source, entry.State)));
        Assert.Equal(SkillSources.Bundled, library.Shelves.Look(Name, null).From);

        library.Enable(Name, SkillSources.Store);

        SkillEntry[] both = [.. library.Scan()];
        Assert.Equal([(SkillSources.Store, SkillMethods.Enabled), (SkillSources.Bundled, SkillMethods.Disabled)], both.Select(static entry => (entry.Source, entry.State)));
        Assert.Equal($"the skill of this name enabled is the one from ag1, in {Path.Combine(library.Store, Name)}", both[1].Note);
        Assert.Equal(SkillSources.Store, library.Shelves.Look(Name, null).From);

        library.Disable(Name);
        Assert.Equal(SkillSources.Bundled, library.Shelves.Look(Name, null).From);
    }

    [Fact]
    public void A_request_for_a_short_video_matches_the_bundled_skill()
    {
        SkillLibrary library = Library();

        Assert.Equal([Name], SkillMatcher.Suggest(library.Shelves.Shelf(), "Make a short video about how photosynthesis works.", []), StringComparer.Ordinal);
        Assert.Equal([Name], SkillMatcher.Suggest(library.Shelves.Shelf(), "Can you animate this diagram as a 20 second explainer?", []), StringComparer.Ordinal);
        Assert.Empty(SkillMatcher.Suggest(library.Shelves.Shelf(), "Fix the failing unit test in the parser.", []));
    }

    [Fact]
    public void The_skills_the_repository_ships_are_each_listed_in_the_tail_within_its_budget()
    {
        string[] shipped = [.. Directory.GetDirectories(Path.Combine(RepositoryPaths.Root, "skills")).Order(StringComparer.Ordinal)];
        BundledInstall.Of(Install, shipped);
        SkillLibrary library = SkillLibrary.In(Path.Combine(_root, "data"), home: null, Bundled);
        SkillShelf shelf = library.Shelves.Shelf();
        static int Units(IReadOnlyList<string> lines) => "\n<skills>\n</skills>".Length + lines.Sum(static line => line.Length + 1);

        IReadOnlyList<string> lines = SkillSection.Lines(shelf);
        int units = Units(lines);

        Assert.Equal(shipped.Select(Path.GetFileName), shelf.Listed.Select(static skill => skill.Name), StringComparer.Ordinal);
        Assert.All(shelf.Listed, skill => Assert.Contains(lines, line => line.StartsWith(skill.Name + ": ", StringComparison.Ordinal)));
        Assert.True(units <= SkillBudgets.ListUnits, string.Create(CultureInfo.InvariantCulture, $"{units} units"));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the shipped skills: {units} units"));
        foreach (SkillListing skill in shelf.Listed)
        {
            int without = Units(SkillSection.Lines(new SkillShelf([.. shelf.Skills.Where(other => !string.Equals(other.Name, skill.Name, StringComparison.Ordinal))], library.Shelves)));
            TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{skill.Name}: its listing {skill.Name.Length + 2 + skill.Listing.Length} characters, {(lines.Contains(skill.Name + ": " + skill.Listing, StringComparer.Ordinal) ? "shown whole" : "cut")}; the section grows by {units - without} with it"));
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(50)]
    public void The_tail_with_the_bundled_skill_added_stays_within_its_budget(int others)
    {
        SkillLibrary library = Library();
        SkillListing bundled = Assert.Single(library.Shelves.Shelf().Skills);
        SkillListing[] listings = [bundled, .. Enumerable.Range(0, others).Select(static index => new SkillListing(
            string.Create(CultureInfo.InvariantCulture, $"skill-{index:D2}"),
            "Writes or checks one kind of document for the team, in its house style. Use when the user asks for that document or for a review of one.",
            "sha256:00"))];

        IReadOnlyList<string> lines = SkillSection.Lines(new SkillShelf(listings, library.Shelves));
        int units = "\n<skills>\n</skills>".Length + lines.Sum(static line => line.Length + 1);
        int tokens = (units + 2) / 3;

        Assert.True(tokens <= SkillBudgets.ListTokens, string.Create(CultureInfo.InvariantCulture, $"{tokens} tokens"));
        Assert.Contains(lines, static line => line.StartsWith(Name + ": ", StringComparison.Ordinal));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"bundled + {others} skills: {units} units, about {tokens} tokens"));
    }
}
