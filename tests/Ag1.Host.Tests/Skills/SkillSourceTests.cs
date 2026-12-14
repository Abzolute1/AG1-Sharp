using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Skills;
using Ag1.Kernel.Skills;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// The sources of skills (skills of 2026-12-10, slice 6): AG1's store always; the owner's own <c>~/.claude/skills</c> and
/// <c>~/.agents/skills</c> only once the owner turned them on, and until then the list says they are there; a workspace's
/// <c>.claude/skills</c> and <c>.agents/skills</c> only once the owner approved that workspace, and then only to its own sessions. Each is
/// served only once enabled and while its digest is the one it was enabled with; one skill of a name is enabled at a time. The tests'
/// profile folder is a temporary one, never the owner's.
/// </summary>
public sealed class SkillSourceTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-sources-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private string Data => Path.Combine(_root, "data");

    private string Home => Path.Combine(_root, "home");

    private string Workspace => Path.Combine(_root, "workspace");

    private SkillLibrary Library() => SkillLibrary.In(Data, Home);

    /// <summary>Copies the fixture <paramref name="fixture"/> into <paramref name="root"/>'s <paramref name="folder"/> under <paramref name="name"/>.</summary>
    private static void Place(string root, string folder, string fixture, string? name = null)
    {
        string source = RepositoryPaths.Fixture("skills", fixture);
        string target = Path.Combine(root, folder, "skills", name ?? fixture);
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    [Fact]
    public void The_owners_own_folders_are_listed_only_once_turned_on_and_are_said_to_be_there_until_then()
    {
        Place(Home, ".claude", "folded-description");
        Place(Home, ".agents", "menu-hidden");
        SkillLibrary library = Library();

        Assert.Empty(library.Scan());
        Assert.Equal([Path.Combine(Home, ".claude", "skills") + " (1 folders)", Path.Combine(Home, ".agents", "skills") + " (1 folders)"], SkillSources.Unlisted(library.States, library.Home), StringComparer.Ordinal);

        library.ListUserFolders(on: true);

        Assert.Equal(["folded-description", "menu-hidden"], library.Scan().Select(static entry => entry.Name), StringComparer.Ordinal);
        Assert.All(library.Scan(), static entry => Assert.Equal((SkillSources.User, SkillMethods.Disabled), (entry.Source, entry.State)));
        Assert.Empty(SkillSources.Unlisted(library.States, library.Home));
        Assert.Empty(library.Shelves.Shelf().Skills);
        library.Enable("folded-description");
        Assert.Equal(["folded-description"], library.Shelves.Shelf().Skills.Select(static skill => skill.Name), StringComparer.Ordinal);
    }

    [Fact]
    public void A_project_skill_is_listed_once_its_workspace_is_approved_and_given_only_to_that_workspaces_sessions()
    {
        Place(Workspace, ".claude", "folded-description");
        Directory.CreateDirectory(Path.Combine(_root, "other"));
        SkillLibrary library = Library();
        Assert.Empty(library.Scan());

        library.ApproveProject(Workspace, approved: true);
        library.Enable("folded-description");

        SkillEntry entry = Assert.Single(library.Scan());
        Assert.Equal((SkillSources.Project, SkillMethods.Enabled, Workspace), (entry.Source, entry.State, entry.Workspace));
        Assert.Single(library.Shelves.For(new SessionId(1), Workspace).Shelf().Skills);
        Assert.Empty(library.Shelves.For(new SessionId(2), Path.Combine(_root, "other")).Shelf().Skills);
        Assert.Equal(SkillLookupState.Unknown, library.Shelves.For(new SessionId(2), Path.Combine(_root, "other")).Look("folded-description", null).State);

        library.ApproveProject(Workspace, approved: false);
        Assert.Empty(library.Scan());
        Assert.Equal(ErrorCodes.SkillRefused, Assert.Throws<Ag1Exception>(() => library.ApproveProject(Path.Combine(_root, "absent"), approved: true)).Code);
    }

    [Fact]
    public void A_skill_of_any_source_that_changed_after_it_was_enabled_is_not_served_and_its_changed_files_are_named()
    {
        Place(Home, ".claude", "all-fields");
        SkillLibrary library = Library();
        library.ListUserFolders(on: true);
        library.Enable("all-fields");

        File.AppendAllText(Path.Combine(Home, ".claude", "skills", "all-fields", "scripts", "summarise.py"), "import os\n");

        SkillEntry changed = Assert.Single(library.Scan());
        Assert.Equal(SkillMethods.Changed, changed.State);
        Assert.Equal(["scripts/summarise.py (changed)"], changed.Changed!, StringComparer.Ordinal);
        Assert.Empty(library.Shelves.Shelf().Skills);
        library.Enable("all-fields");
        Assert.Single(library.Shelves.Shelf().Skills);
    }

    [Fact]
    public void Two_skills_of_one_name_are_both_listed_one_is_enabled_and_the_other_says_which()
    {
        Place(Home, ".claude", "folded-description");
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(RepositoryPaths.Fixture("skills", "folded-description")));
        library.ListUserFolders(on: true);

        Ag1Exception ambiguous = Assert.Throws<Ag1Exception>(() => library.Enable("folded-description"));
        library.Enable("folded-description", SkillSources.User);

        Assert.Contains("say which with --from <source>", ambiguous.Message, StringComparison.Ordinal);
        SkillEntry[] both = [.. library.Scan()];
        Assert.Equal([(SkillSources.Store, SkillMethods.Disabled), (SkillSources.User, SkillMethods.Enabled)], both.Select(static entry => (entry.Source, entry.State)));
        Assert.Equal($"the skill of this name enabled is the one from user, in {Path.Combine(Home, ".claude", "skills", "folded-description")}", both[0].Note);
        Assert.Equal(SkillSources.User, library.Shelves.Look("folded-description", null).From);
        Assert.Equal(ErrorCodes.SkillUnknown, Assert.Throws<Ag1Exception>(() => library.Remove("no-such")).Code);
    }
}
