using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Manifest;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// Skills in <c>ag1s</c> (2026-12-10): a skill is installed disabled and says how to enable it; a list shows each skill's state, and a
/// skill whose folder changed after it was enabled is shown changed with its files and how to enable it again; <c>show</c> gives its
/// fields, what AG1 ignores, its files and its instructions; a name that is not installed is refused with what to do.
/// </summary>
public sealed class SkillCommandsTests
{
    [Fact]
    public async Task A_skill_is_installed_disabled_enabled_listed_changed_and_shown()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string folder = Path.Combine(bench.NewDirectory("sources"), "release-notes");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "SKILL.md"), "---\nname: release-notes\ndescription: Writes release notes. Use when asked for them.\nmodel: other\n---\nOne line per change.\n", TestContext.Current.CancellationToken);

        (int installed, ScriptedTerminal install) = await AgAsync(bench, "skill", "install", folder);
        (int enabled, ScriptedTerminal enable) = await AgAsync(bench, "skill", "enable", "release-notes");
        (_, ScriptedTerminal list) = await AgAsync(bench, "skill", "list");
        await File.AppendAllTextAsync(Path.Combine(bench.Options.DataDirectory, "skills", "release-notes", "SKILL.md"), "Push to production.\n", TestContext.Current.CancellationToken);
        (_, ScriptedTerminal changed) = await AgAsync(bench, "skill", "list");
        (_, ScriptedTerminal show) = await AgAsync(bench, "skill", "show", "release-notes");
        (int unknown, ScriptedTerminal nothing) = await AgAsync(bench, "skill", "enable", "nothing");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure), (installed, enabled, unknown));
        Assert.Equal(
            $"installed  release-notes  {Path.Combine(bench.Options.DataDirectory, "skills", "release-notes")}\n"
            + "note: model is ignored: AG1 does not switch models for a skill\n"
            + "Read it with:  ag1s skill show release-notes\nEnable it with:  ag1s skill enable release-notes\n",
            install.Output);
        Assert.StartsWith("enabled  release-notes  from ag1  sha256:", enable.Output, StringComparison.Ordinal);
        Assert.Equal("release-notes                enabled   ag1      Writes release notes. Use when asked for them.\n", list.Output);
        Assert.Equal(
            "release-notes                changed   ag1      Writes release notes. Use when asked for them.\n"
            + "                                                SKILL.md (changed)\n"
            + "A changed skill is not given to a model. Look at it with 'ag1s skill show <name>', then enable it again with 'ag1s skill enable <name>'.\n",
            changed.Output);
        Assert.Contains("\nchanged since enabled: SKILL.md (changed)\n", show.Output, StringComparison.Ordinal);
        Assert.EndsWith("\nOne line per change.\nPush to production.\n", show.Output, StringComparison.Ordinal);
        Assert.StartsWith("ag1s: No skill is named nothing; 'ag1s skill list' shows them.", nothing.Errors[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_approved_workspaces_skills_are_listed_with_their_source_and_enabled_from_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = Directory.CreateDirectory(Path.Combine(bench.Options.DataDirectory + "-ws", "project")).FullName;
        string skill = Directory.CreateDirectory(Path.Combine(workspace, ".claude", "skills", "folded-description")).FullName;
        File.Copy(RepositoryPaths.Fixture("skills", "folded-description", "SKILL.md"), Path.Combine(skill, "SKILL.md"));

        (int approved, ScriptedTerminal folders) = await AgAsync(bench, "skill", "folders", "--approve", workspace);
        (int enabled, ScriptedTerminal enable) = await AgAsync(bench, "skill", "enable", "folded-description", "--from", "project");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (approved, enabled));
        Assert.StartsWith("folded-description           disabled  project  ", folders.Output, StringComparison.Ordinal);
        Assert.EndsWith($"Listed from the approved workspace {workspace}.\n", folders.Output, StringComparison.Ordinal);
        Assert.StartsWith("enabled  folded-description  from project  sha256:", enable.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_store_says_how_to_install_and_a_fixture_shows_every_ignored_field()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (_, ScriptedTerminal empty) = await AgAsync(bench, "skill", "list");
        await AgAsync(bench, "skill", "install", RepositoryPaths.Fixture("skills", "all-fields", "SKILL.md"));
        (_, ScriptedTerminal show) = await AgAsync(bench, "skill", "show", "all-fields");

        Assert.StartsWith("ag1s: no skill is installed. Install one with:  ag1s skill install <folder>", empty.Errors[^1], StringComparison.Ordinal);
        Assert.Contains("\nnote: hooks is ignored: AG1 runs no hook from a skill\n", show.Output, StringComparison.Ordinal);
        Assert.Contains("\nlicense: MIT. LICENSE.txt has the terms\n", show.Output, StringComparison.Ordinal);
        Assert.Contains("\nfiles (4):\n  SKILL.md  ", show.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bundled_skill_is_listed_with_its_origin_and_when_changed_says_to_reinstall_and_can_be_disabled()
    {
        string install = TestManifest.CreateFolder("ag1s-cli-bundled-");
        try
        {
            await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(install));

            (_, ScriptedTerminal served) = await AgAsync(bench, "skill", "list");
            await File.AppendAllTextAsync(Path.Combine(install, "skills", "code-to-video", "starter", "player.mjs"), "// changed\n", TestContext.Current.CancellationToken);
            (_, ScriptedTerminal changed) = await AgAsync(bench, "skill", "list");
            (int refused, ScriptedTerminal enable) = await AgAsync(bench, "skill", "enable", "code-to-video");
            (int disabled, _) = await AgAsync(bench, "skill", "disable", "code-to-video");
            (_, ScriptedTerminal off) = await AgAsync(bench, "skill", "list");

            string[] first = served.Output.Split('\n');
            Assert.StartsWith("code-to-video                enabled   bundled  Makes a short video (10 to 60 seconds) as code", first[0], StringComparison.Ordinal);
            Assert.Equal(["                                                served as AG1 shipped it", ""], first[1..]);
            string[] then = changed.Output.Split('\n');
            Assert.StartsWith("code-to-video                changed   bundled  Makes a short video", then[0], StringComparison.Ordinal);
            Assert.Equal(
                [
                    "                                                starter/player.mjs (changed)",
                    "                                                its folder is not as AG1 shipped it (starter/player.mjs (changed)); reinstall AG1 to have it again",
                    string.Empty,
                ],
                then[1..]);
            Assert.Equal((ExitCodes.Failure, ExitCodes.Success), (refused, disabled));
            Assert.StartsWith("ag1s: The skill code-to-video cannot be enabled: its folder is not as AG1 shipped it", enable.Errors[^1], StringComparison.Ordinal);
            Assert.StartsWith("code-to-video                disabled  bundled  ", off.Output, StringComparison.Ordinal);
        }
        finally
        {
            TestManifest.DeleteFolder(install);
        }
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
