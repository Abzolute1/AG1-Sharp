using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// The skills' methods over the pipe (2026-12-10): any connection may list and show skills; only the owner may install, enable, disable
/// or remove one, and an automation connection is refused with the role's code; the store is in the Host's data folder.
/// </summary>
public sealed class SkillIpcTests
{
    [Fact]
    public async Task The_owner_installs_and_enables_a_skill_and_automation_may_only_read()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string fixture = RepositoryPaths.Fixture("skills", "all-fields");

        HostCallException install = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(fixture)));
        SkillShowBody installed = await owner.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(fixture));
        HostCallException enable = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody("all-fields")));
        SkillShowBody enabled = await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody("all-fields"));
        SkillListBody listed = await automation.CallAsync<EmptyBody, SkillListBody>(SkillMethods.List, new EmptyBody());
        SkillShowBody shown = await automation.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Show, new SkillRefBody("all-fields"));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Show, new SkillRefBody("nothing")));

        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.RoleNotPermitted.Value, ErrorCodes.SkillUnknown.Value), (install.Code, enable.Code, unknown.Code));
        Assert.Equal((SkillMethods.Disabled, SkillMethods.Enabled), (installed.Skill.State, enabled.Skill.State));
        Assert.Equal(Path.Combine(bench.Options.DataDirectory, "skills"), listed.Store);
        Assert.Equal(["all-fields"], listed.Skills.Select(static skill => skill.Name), StringComparer.Ordinal);
        Assert.Equal(Path.Combine(bench.Options.DataDirectory, "skills", "all-fields"), shown.Folder);
        Assert.Contains("allowed-tools is ignored: a skill grants no tool or permission in AG1, so the tools it names are asked about as any other call is", shown.Notes, StringComparer.Ordinal);
        Assert.Equal("ag1-fixtures", shown.Metadata!["author"]);
    }

    [Fact]
    public async Task Only_the_owner_approves_a_workspaces_skill_folders_and_the_list_then_shows_its_skills_with_their_source()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string workspace = bench.NewDirectory();
        string skill = Directory.CreateDirectory(Path.Combine(workspace, ".agents", "skills", "folded-description")).FullName;
        File.Copy(RepositoryPaths.Fixture("skills", "folded-description", "SKILL.md"), Path.Combine(skill, "SKILL.md"));

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SkillFoldersBody, SkillListBody>(SkillMethods.Folders, new SkillFoldersBody(Approve: workspace)));
        SkillListBody before = await owner.CallAsync<EmptyBody, SkillListBody>(SkillMethods.List, new EmptyBody());
        SkillListBody approved = await owner.CallAsync<SkillFoldersBody, SkillListBody>(SkillMethods.Folders, new SkillFoldersBody(Approve: workspace));
        SkillShowBody enabled = await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody("folded-description", "project"));
        SkillListBody withdrawn = await owner.CallAsync<SkillFoldersBody, SkillListBody>(SkillMethods.Folders, new SkillFoldersBody(Withdraw: workspace));

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Empty(before.Skills);
        Assert.Null(before.Unlisted);
        Assert.Equal([Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace))], approved.Projects!, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(("folded-description", "project", SkillMethods.Disabled), (approved.Skills[0].Name, approved.Skills[0].Source, approved.Skills[0].State));
        Assert.Equal((SkillMethods.Enabled, skill), (enabled.Skill.State, enabled.Folder));
        Assert.Empty(withdrawn.Skills);
    }
}
