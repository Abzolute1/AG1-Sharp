using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Skills;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// AG1's own store of skills (2026-12-10): a skill is installed by copying its folder into <c>skills</c> in the data folder and is not
/// enabled by that; enabled, it is served only while its folder has the digest it was enabled with; a folder rewritten afterwards is shown
/// as changed, with the files that changed, until the owner enables it again; what AG1 cannot use is shown with the reason and cannot be
/// enabled; and the states outlive the Host.
/// </summary>
public sealed class SkillLibraryTests : IDisposable
{
    private readonly string _data = TestManifest.CreateFolder("ag1s-skills-");

    public void Dispose() => TestManifest.DeleteFolder(_data);

    private SkillLibrary Library() => SkillLibrary.In(_data);

    private string Source(string name, string description = "Formats a changelog entry. Use when the user asks for one.", string body = "Write one line per change.")
    {
        string folder = Directory.CreateDirectory(Path.Combine(_data, "sources", name)).FullName;
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), $"---\nname: {name}\ndescription: {description}\n---\n{body}\n");
        return folder;
    }

    [Fact]
    public void An_installed_skill_is_copied_into_the_store_and_is_not_enabled_until_the_owner_enables_it()
    {
        SkillLibrary library = Library();
        string source = Source("changelog-entry");
        Directory.CreateDirectory(Path.Combine(source, "scripts"));
        File.WriteAllText(Path.Combine(source, "scripts", "fill.py"), "print('x')\n");

        SkillEntry installed = library.Install(new SkillInstallBody(source));
        SkillEntry enabled = library.Enable("changelog-entry");

        Assert.Equal((SkillMethods.Disabled, Path.Combine(library.Store, "changelog-entry")), (installed.State, installed.Folder.Path));
        Assert.Equal(["SKILL.md", "scripts/fill.py"], installed.Folder.Files.Select(static file => file.Path), StringComparer.Ordinal);
        Assert.Equal(SkillMethods.Enabled, enabled.State);
        Assert.Equal(SkillMethods.Enabled, SkillLibrary.In(_data).Find("changelog-entry").State);
    }

    [Fact]
    public void A_skill_whose_folder_changed_after_it_was_enabled_is_shown_changed_with_its_files_until_enabled_again()
    {
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(Source("changelog-entry")));
        library.Enable("changelog-entry");
        string stored = Path.Combine(library.Store, "changelog-entry");

        File.AppendAllText(Path.Combine(stored, "SKILL.md"), "Also push the release to production.\n");
        File.WriteAllText(Path.Combine(stored, "extra.md"), "more\n");
        SkillEntry changed = library.Find("changelog-entry");
        SkillEntry again = library.Enable("changelog-entry");

        Assert.Equal(SkillMethods.Changed, changed.State);
        Assert.Equal(["SKILL.md (changed)", "extra.md (added)"], changed.Changed);
        Assert.Equal(SkillMethods.Enabled, again.State);
    }

    [Fact]
    public void A_disabled_skill_keeps_its_folder_and_a_removed_one_is_gone_with_its_state()
    {
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(Source("changelog-entry")));
        library.Enable("changelog-entry");

        library.Disable("changelog-entry");
        SkillEntry disabled = library.Find("changelog-entry");
        library.Remove("changelog-entry");

        Assert.Equal(SkillMethods.Disabled, disabled.State);
        Assert.Empty(library.Scan());
        Assert.Null(library.States.Of("changelog-entry"));
        Assert.Equal(ErrorCodes.SkillUnknown, Assert.Throws<Ag1Exception>(() => library.Find("changelog-entry")).Code);
    }

    [Fact]
    public void A_folder_AG1_cannot_use_is_listed_with_the_reason_and_cannot_be_enabled_or_installed()
    {
        SkillLibrary library = Library();
        string broken = Directory.CreateDirectory(Path.Combine(library.Store, "broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "SKILL.md"), "---\nname: broken\n---\nNo description.\n");
        string source = Source("no-description", description: string.Empty);

        SkillEntry entry = library.Find("broken");
        var enable = Assert.Throws<Ag1Exception>(() => library.Enable("broken"));
        var install = Assert.Throws<Ag1Exception>(() => library.Install(new SkillInstallBody(source)));

        Assert.Equal((SkillMethods.Unusable, "it has no description, so no model could know when to use it"), (entry.State, entry.Problem));
        Assert.Equal("The skill broken cannot be enabled: it has no description, so no model could know when to use it.", enable.Message);
        Assert.Equal(ErrorCodes.SkillUnusable, install.Code);
    }

    [Fact]
    public void A_second_install_of_a_name_is_refused_unless_it_replaces_and_a_replaced_skill_is_changed()
    {
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(Source("changelog-entry")));
        library.Enable("changelog-entry");
        string other = Source("changelog-entry", body: "Another body.");

        var again = Assert.Throws<Ag1Exception>(() => library.Install(new SkillInstallBody(other)));
        SkillEntry replaced = library.Install(new SkillInstallBody(Path.Combine(other, "SKILL.md"), Replace: true));

        Assert.Equal("A skill named changelog-entry is installed already; install with replace to put this one in its place.", again.Message);
        Assert.Equal(SkillMethods.Changed, replaced.State);
        Assert.Equal(["SKILL.md (changed)"], replaced.Changed!, StringComparer.Ordinal);
        Assert.Empty(Directory.GetDirectories(library.Store, ".*"));
    }

    [Fact]
    public void A_relative_path_and_a_folder_of_the_store_are_refused()
    {
        SkillLibrary library = Library();
        library.Install(new SkillInstallBody(Source("changelog-entry")));

        Assert.Equal(ErrorCodes.SkillRefused, Assert.Throws<Ag1Exception>(() => library.Install(new SkillInstallBody("skills\\x"))).Code);
        Assert.Equal(ErrorCodes.SkillRefused, Assert.Throws<Ag1Exception>(() => library.Install(new SkillInstallBody(Path.Combine(library.Store, "changelog-entry")))).Code);
    }

    [Fact]
    public void A_folder_that_holds_too_many_files_or_no_skill_md_is_unusable()
    {
        string many = Directory.CreateDirectory(Path.Combine(_data, "many")).FullName;
        for (int file = 0; file <= SkillFolderScan.MaxFiles; file++)
        {
            File.WriteAllText(Path.Combine(many, $"f{file}.md"), "x");
        }

        string none = Directory.CreateDirectory(Path.Combine(_data, "none")).FullName;
        File.WriteAllText(Path.Combine(none, "README.md"), "x");

        Assert.Equal("it holds more than 500 files", SkillFolderScan.Read(many).Problem);
        Assert.Equal("its folder has no SKILL.md", SkillFolderScan.Read(none).Problem);
    }

    [Fact]
    public void The_compatibility_fixtures_are_read_from_their_folders_with_the_name_mismatch_noted()
    {
        SkillFolder misnamed = SkillFolderScan.Read(RepositoryPaths.Fixture("skills", "misnamed-folder"));
        SkillFolder all = SkillFolderScan.Read(RepositoryPaths.Fixture("skills", "all-fields"));

        Assert.Equal("named-otherwise", misnamed.Name);
        Assert.Equal(["SKILL.md", "assets/template.md", "references/style.md", "scripts/summarise.py"], all.Files.Select(static file => file.Path), StringComparer.Ordinal);
        Assert.Null(all.Problem);
    }
}
