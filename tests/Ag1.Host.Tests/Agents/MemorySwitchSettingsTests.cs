using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Host.Agents;
using Ag1.Host.Providers;
using Ag1.Host.Tests.Support;
using Ag1.Kernel;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Agents;

/// <summary>
/// The owner's memory switches (owner memory of 2026-12-12): memories about the owner and notes about folders are on until the owner turns
/// them off with <c>session.settings.set</c> and no session; the change is kept in <c>agents.json</c>, told to every subscriber, refused to
/// an automation connection and to one session alone, and given to every session's next turn.
/// </summary>
public sealed class MemorySwitchSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_alone_turns_memories_off_and_on_for_every_session_and_it_is_kept_and_announced()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        SessionSettingsBody before = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        SessionSettingsBody off = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(OwnerMemory: false));
        await owner.WaitForAsync<SessionSettingsBody>(AgentMethods.Changed, static changed => changed is { SessionId: null, OwnerMemory: false });
        SessionSettingsBody folders = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(FolderMemory: false));
        HostCallException notOwner = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(OwnerMemory: true)));
        HostCallException oneSession = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, OwnerMemory: true)));
        SessionSettingsBody read = await automation.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        using (JsonDocument stored = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(bench.Options.DataDirectory, "agents.json"), Ct)))
        {
            Assert.False(stored.RootElement.GetProperty("ownerMemory").GetBoolean());
        }

        SessionSettingsBody on = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(OwnerMemory: true, FolderMemory: true));

        Assert.Equal(((bool?)null, (bool?)null), (before.OwnerMemory, before.FolderMemory));
        Assert.Equal(((bool?)false, (bool?)null), (off.OwnerMemory, off.FolderMemory));
        Assert.Equal(((bool?)false, (bool?)false), (folders.OwnerMemory, folders.FolderMemory));
        Assert.Equal(((bool?)false, (bool?)false), (read.OwnerMemory, read.FolderMemory));
        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.TextMalformed.Value), (notOwner.Code, oneSession.Code));
        Assert.Equal(((bool?)null, (bool?)null), (on.OwnerMemory, on.FolderMemory));
    }

    [Fact]
    public async Task A_sessions_next_turn_is_given_the_switches_as_the_owner_set_them_now()
    {
        string data = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-memory-switch-");
        try
        {
            var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream("{}"u8.ToArray()), 404, "application/json")));
            var settings = new AgentSettings(data);
            var models = new SessionModels(new ModelCatalog(new ModelStore(data), ProviderProfile.AnthropicDefault), new KernelOptions(new byte[32]), egress, TimeProvider.System) { Agents = settings };
            SessionId session = SessionId.New(new Ag1.Testing.SequentialIdSource());

            KernelOptions first = await models.OptionsAsync(session, Ct);
            settings.SetMemory(owner: false, folders: null);
            KernelOptions second = await models.OptionsAsync(session, Ct);
            settings.SetMemory(owner: null, folders: false);
            KernelOptions third = await models.OptionsAsync(session, Ct);
            var reopened = new AgentSettings(data);

            Assert.Equal((true, true), (first.OwnerMemory, first.FolderMemory));
            Assert.Equal((false, true), (second.OwnerMemory, second.FolderMemory));
            Assert.Equal((false, false), (third.OwnerMemory, third.FolderMemory));
            Assert.Equal((false, false), (reopened.OwnerMemory, reopened.FolderMemory));
        }
        finally
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(data);
        }
    }
}
