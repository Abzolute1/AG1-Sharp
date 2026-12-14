using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Exam;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// The bundled skill in a real sandbox (skills of 2026-12-10): <c>/code-to-video &lt;subject&gt;</c> places the skill with the subject as
/// its arguments, and the copy command its <c>SKILL.md</c> gives, single quotes and all, with <c>${CLAUDE_SKILL_DIR}</c> made the
/// absolute folder the Host names, runs in the session's container and brings every starter file into the workspace byte for byte.
/// </summary>
public sealed class BundledSandboxTests : IDisposable
{
    private const string Name = "code-to-video";

    // The session's identity is not known before it is made, so the scripted model cannot write the folder itself: the command finds the
    // session's directory from the container's own profile (<session>\scratch-t2\profile), takes the copy line from the staged SKILL.md,
    // makes ${CLAUDE_SKILL_DIR} that folder as the Host does in the text it serves, and runs the line as it stands.
    private const string ExactCopy =
        "$d = Join-Path (Split-Path (Split-Path $env:USERPROFILE)) 'skills-staged\\code-to-video'; "
        + "$line = (Get-Content -LiteralPath (Join-Path $d 'SKILL.md') | Where-Object { $_ -like 'Copy-Item*' } | Select-Object -First 1).Replace('${CLAUDE_SKILL_DIR}', $d); "
        + "Write-Output $line; Invoke-Expression $line; (Get-ChildItem -Recurse -File).Count";

    private readonly string _install = TestManifest.CreateFolder("ag1s-bundled-install-");

    public void Dispose() => TestManifest.DeleteFolder(_install);

    [Fact]
    public async Task Invoking_the_bundled_skill_places_it_and_its_exact_copy_command_brings_the_starter_files_into_the_workspace()
    {
        await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(_install));
        TestClient owner = await bench.ConnectAsync();
        string workspace = bench.NewDirectory();
        await bench.GrantAsync(workspace);
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "shell", ShellOutput.Json("command", ExactCopy))),
            ModelScript.Say("Copied.")));

        TurnResultBody turn = await owner.PromptAsync(session.SessionId, "/" + Name + " a 20-second explainer of how a hash map works");

        Assert.Equal("Copied.", turn.FinalText);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        SkillLoaded loaded = Assert.Single(events.OfType<SkillLoaded>());
        Assert.Equal((Name, SkillTriggers.Owner), (loaded.Name, loaded.Trigger));
        string output = await ShellOutput.OfAsync(bench, events, Assert.Single(events.OfType<OpProposed>(), static proposed => proposed.Kind is "shell"));
        string staged = Path.Combine(bench.Options.DataDirectory, "sessions", session.SessionId.ToString(), "skills-staged", Name);
        Assert.Contains("Copy-Item -Path '" + staged + "\\starter\\*' -Destination $PWD.ProviderPath -Recurse -Force", output, StringComparison.Ordinal);
        string starter = RepositoryPaths.Fixture("bundled", "skills", Name, "starter");
        string[] files = [.. Directory.GetFiles(starter, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(starter, file)).Order(StringComparer.Ordinal)];
        Assert.Equal(20, files.Length);
        Assert.Equal(files, Directory.GetFiles(workspace, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(workspace, file)).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (string file in files)
        {
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(starter, file), TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(Path.Combine(workspace, file), TestContext.Current.CancellationToken));
        }
    }
}
