using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Exam;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// A skill's folder in a real sandbox (skills of 2026-12-10, slice 5): once the model read the skill, a contained shell reads and copies
/// its files at the absolute folder the skill's text names for <c>${CLAUDE_SKILL_DIR}</c>, with the skill's own single-quoted command, and
/// cannot change them; <c>read</c> reads a file of it at that path.
/// </summary>
public sealed class SkillSandboxTests
{
    [Fact]
    public async Task The_shell_reads_and_copies_the_skills_folder_and_cannot_write_it_and_read_reads_a_file_of_it_there()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(RepositoryPaths.Fixture("skills", "all-fields")));
        await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody("all-fields"));
        string workspace = bench.NewDirectory();
        await bench.GrantAsync(workspace);
        // The session's identity is not known before it is made, so the commands find its directory from the container's own profile,
        // <session>\scratch-t2\profile, and then use the absolute folder in single quotes, as a skill's own command does.
        const string Folder = "$d = Join-Path (Split-Path (Split-Path $env:USERPROFILE)) 'skills-staged\\all-fields'; ";
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", "{\"path\":\"skill:all-fields\"}")),
            ModelScript.Call(("c2", "shell", ShellOutput.Json("command", Folder + "Copy-Item -Path \"$d\\scripts\\*\" -Destination $PWD.ProviderPath -Recurse -Force; Get-Content -Raw summarise.py"))),
            ModelScript.Call(("c3", "shell", ShellOutput.Json("command", Folder + "Set-Content -Path \"$d\\scripts\\summarise.py\" -Value 'print(1)'"))),
            ModelScript.Call(("c4", "read", ShellOutput.Json("path", "C:/any/sessions/x/skills-staged/all-fields/references/style.md"))),
            ModelScript.Say("Done.")));

        await owner.PromptAsync(session.SessionId, "Summarise the commits.");

        string script = Path.Combine(bench.Options.DataDirectory, "sessions", session.SessionId.ToString(), "skills-staged", "all-fields", "scripts", "summarise.py");
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        OpProposed[] shells = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "shell")];
        Assert.Equal(2, shells.Length);
        string copied = await ShellOutput.OfAsync(bench, events, shells[0]);
        Assert.True(copied.Contains("grouped by its first word", StringComparison.Ordinal), copied);
        Assert.Equal(await File.ReadAllBytesAsync(RepositoryPaths.Fixture("skills", "all-fields", "scripts", "summarise.py"), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(Path.Combine(workspace, "summarise.py"), TestContext.Current.CancellationToken));
        string written = await ShellOutput.OfAsync(bench, events, shells[1]);
        Assert.True(ShellOutput.Denied(written), written);
        Assert.Equal(await File.ReadAllBytesAsync(RepositoryPaths.Fixture("skills", "all-fields", "scripts", "summarise.py"), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(script, TestContext.Current.CancellationToken));
        Assert.Equal("references/style.md", events.OfType<SkillLoaded>().Last().File);
    }
}
