using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// A session's project instructions through the Host (2026-12-10): the answer that opens a session names the file and its size; each
/// turn is compiled with the file as it is when the turn starts, which the journal records; and the owner, alone, turns them off and on
/// for every session from its next turn. Each bench holds one session, so every request the journal holds is that session's.
/// </summary>
public sealed class ProjectInstructionsSessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<InstructionsRecord?>> CompiledAsync(TestClient client)
    {
        JournalReadResultBody read = await client.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(1, 1_024));
        return [.. read.Events
            .Where(static one => one.Type is EventTypes.ContextCompiled)
            .Select(static one => ((ContextCompiled)EventRegistry.Decode(one.Type, one.SchemaVersion, CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(one.Payload.GetRawText())))).Parts?.Instructions)];
    }

    [Fact]
    public async Task A_session_is_told_of_the_file_and_each_turn_is_compiled_with_it_as_it_was_when_the_turn_started()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string folder = bench.NewDirectory("project");
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), "Use pnpm.\n", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);

        SessionInfoBody created = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three.")));
        await owner.PromptAsync(created.SessionId, "first");
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), "Use pnpm, and lint.\n", Ct);
        await owner.PromptAsync(created.SessionId, "second");
        File.Delete(Path.Combine(folder, "AGENTS.md"));
        await owner.PromptAsync(created.SessionId, "third");

        Assert.Equal(new InstructionsBody("AGENTS.md", 10, 10), created.Instructions);
        IReadOnlyList<InstructionsRecord?> compiled = await CompiledAsync(owner);
        Assert.Equal(3, compiled.Count);
        Assert.Equal((10L, 20L), (compiled[0]!.Bytes, compiled[1]!.Bytes));
        Assert.All(compiled.Take(2), static record => Assert.Equal("AGENTS.md", record!.File));
        Assert.NotEqual(compiled[0]!.Digest, compiled[1]!.Digest);
        Assert.Null(compiled[2]);
    }

    [Fact]
    public async Task The_owner_turns_them_off_and_on_for_every_session_from_its_next_turn_and_nobody_else_may()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string folder = bench.NewDirectory("project");
        await File.WriteAllTextAsync(Path.Combine(folder, "CLAUDE.md"), "Be brief.\n", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionInfoBody created = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three.")));

        SessionSettingsBody before = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        await owner.PromptAsync(created.SessionId, "first");
        SessionSettingsBody off = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Instructions: false));
        await owner.PromptAsync(created.SessionId, "second");
        HostCallException notOwner = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Instructions: true)));
        HostCallException oneSession = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(created.SessionId, Instructions: true)));
        SessionSettingsBody on = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Instructions: true));
        await owner.PromptAsync(created.SessionId, "third");

        Assert.Equal(new InstructionsBody("CLAUDE.md", 10, 10), created.Instructions);
        Assert.Equal(((bool?)null, (bool?)false, (bool?)null), (before.Instructions, off.Instructions, on.Instructions));
        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.TextMalformed.Value), (notOwner.Code, oneSession.Code));
        IReadOnlyList<InstructionsRecord?> compiled = await CompiledAsync(owner);
        Assert.Equal(["CLAUDE.md", null, "CLAUDE.md"], compiled.Select(static record => record?.File), StringComparer.Ordinal);
    }
}
