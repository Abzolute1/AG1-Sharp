using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Skills;
using Ag1.Kernel.Skills;
using Ag1.Security.Windows.Launching;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// A skill's whole folder for the session's sandbox (skills of 2026-12-10, slice 5): given the instructions, the session has the folder
/// staged in its own directory, every file checked against the digest it was enabled with, and its tier containers given read-and-execute
/// there and nothing more; <c>${CLAUDE_SKILL_DIR}</c> becomes that absolute folder; a staged copy that no longer matches is made again
/// before the skill is served; a skill whose folder changed is neither served nor staged.
/// </summary>
public sealed class SkillStagingTests : IDisposable
{
    private readonly string _data = TestManifest.CreateFolder("ag1s-staging-");
    private readonly SessionId _session = new(7);

    public void Dispose() => TestManifest.DeleteFolder(_data);

    private string SessionDirectory => Path.Combine(_data, "sessions", _session.ToString());

    private SkillLibrary Enabled()
    {
        SkillLibrary library = SkillLibrary.In(_data);
        library.Install(new SkillInstallBody(RepositoryPaths.Fixture("skills", "all-fields")));
        library.Enable("all-fields");
        return library;
    }

    private string Staged => Path.Combine(SessionDirectory, "skills-staged", "all-fields");

    [Fact]
    public void The_instructions_stage_the_whole_folder_read_only_to_the_tier_containers_and_name_it_in_the_text()
    {
        SkillLibrary library = Enabled();

        SkillLookup found = library.Shelves.For(_session).Look("all-fields", null);
        SkillText text = SkillText.Serve(found, null, null);

        Assert.Equal((SkillLookupState.Served, Staged), (found.State, found.Directory));
        Assert.Contains("python " + Staged + "/scripts/summarise.py", text.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("${CLAUDE_SKILL_DIR}", text.Text, StringComparison.Ordinal);
        Assert.Contains("Its folder, as it was enabled, is " + Staged + ": shell can read and run its files there and cannot change them", SkillFrame.Render(text), StringComparison.Ordinal);
        Assert.Equal(
            ["SKILL.md", "assets\\template.md", "references\\style.md", "scripts\\summarise.py"],
            Directory.GetFiles(Staged, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Staged, file)).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        Assert.Equal(File.ReadAllBytes(RepositoryPaths.Fixture("skills", "all-fields", "scripts", "summarise.py")), File.ReadAllBytes(Path.Combine(Staged, "scripts", "summarise.py")));
        AuthorizationRuleCollection rules = new DirectoryInfo(StagedSkills.StagedRoot(SessionDirectory)).GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
        FileSystemAccessRule[] granted = [.. rules.OfType<FileSystemAccessRule>()];
        Assert.Equal(3, granted.Length);
        Assert.All(granted, static rule => Assert.Equal(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, rule.FileSystemRights));
    }

    [Fact]
    public void A_staged_copy_that_no_longer_matches_is_made_again_before_the_skill_is_served()
    {
        SkillLibrary library = Enabled();
        _ = library.Shelves.For(_session).Look("all-fields", null);
        string script = Path.Combine(Staged, "scripts", "summarise.py");
        File.WriteAllText(script, "print('changed')\n");

        _ = library.Shelves.For(_session).Look("all-fields", null);

        Assert.Equal(File.ReadAllBytes(RepositoryPaths.Fixture("skills", "all-fields", "scripts", "summarise.py")), File.ReadAllBytes(script));
    }

    [Fact]
    public void A_skill_whose_folder_changed_is_neither_served_nor_staged_and_a_file_read_stages_nothing()
    {
        SkillLibrary library = Enabled();
        File.AppendAllText(Path.Combine(library.Store, "all-fields", "scripts", "summarise.py"), "import os\n");

        SkillLookup changed = library.Shelves.For(_session).Look("all-fields", null);
        library.Enable("all-fields");
        SkillLookup file = library.Shelves.For(_session).Look("all-fields", "references/style.md");

        Assert.Equal(SkillLookupState.Changed, changed.State);
        Assert.Null(changed.Directory);
        Assert.Equal(SkillLookupState.Served, file.State);
        Assert.False(Directory.Exists(Staged));
    }

    [Fact]
    public void A_top_level_readme_and_selftest_folder_never_reach_the_model_or_the_sandbox()
    {
        string source = Path.Combine(_data, "source", "all-fields");
        CopyFixture(source);
        File.WriteAllText(Path.Combine(source, "README.md"), "For maintainers.\n");
        Directory.CreateDirectory(Path.Combine(source, "selftest"));
        File.WriteAllText(Path.Combine(source, "selftest", "check.ps1"), "exit 0\n");
        SkillLibrary library = SkillLibrary.In(_data);
        library.Install(new SkillInstallBody(source));
        library.Enable("all-fields");
        SkillLookup found = library.Shelves.For(_session).Look("all-fields", null);
        SkillLookup readme = library.Shelves.For(_session).Look("all-fields", "README.md");
        SkillLookup selftest = library.Shelves.For(_session).Look("all-fields", "selftest/check.ps1");

        Assert.Equal(["assets/template.md", "references/style.md", "scripts/summarise.py"], found.Files, StringComparer.Ordinal);
        Assert.Equal((SkillLookupState.NoFile, SkillLookupState.NoFile), (readme.State, selftest.State));
        string copy = Staged;
        Assert.False(File.Exists(Path.Combine(copy, "README.md")));
        Assert.False(Directory.Exists(Path.Combine(copy, "selftest")));
        Assert.True(File.Exists(Path.Combine(copy, "scripts", "summarise.py")));
    }

    [Fact]
    public void A_folder_more_than_the_session_may_copy_is_refused_whole_with_its_reason()
    {
        SkillLibrary library = Enabled();
        SkillFolder folder = library.Find("all-fields").Folder;

        (string? directory, string? refusal) = SkillStaging.Stage(_data, _session, folder, maxFiles: 3, maxBytes: 1_000_000);

        Assert.Null(directory);
        Assert.StartsWith("its folder, 4 files and ", refusal, StringComparison.Ordinal);
        Assert.EndsWith("would be more than a session's sandbox is given: 3 files and 1,000,000 bytes in all", refusal, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Staged));
    }

    private static void CopyFixture(string target)
    {
        string source = RepositoryPaths.Fixture("skills", "all-fields");
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    [Fact]
    public void Each_session_has_one_source_and_its_shelves_are_equal()
    {
        SkillLibrary library = Enabled();

        Assert.Same(library.Shelves.For(_session), library.Shelves.For(_session));
        Assert.Equal(library.Shelves.For(_session).Shelf(), library.Shelves.For(_session).Shelf());
        Assert.NotEqual(library.Shelves.For(_session).Shelf(), library.Shelves.For(new SessionId(8)).Shelf());
        Assert.Equal(SkillMethods.Enabled, library.Find("all-fields").State);
    }
}
