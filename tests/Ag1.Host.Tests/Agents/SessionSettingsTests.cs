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
/// The agents settings of a session (parallel subagents of 2026-12-03): the agents limit of new sessions, 4 by default, and a session's
/// own, read by anyone and set by the owner, kept in <c>agents.json</c> and announced to every subscriber; the Ultra switch, offered for a
/// cloud model the catalog marks as able and never for a model on this PC; and both given to the session's next turn.
/// </summary>
public sealed class SessionSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_agents_limit_of_new_sessions_and_of_one_session_is_read_set_kept_and_announced()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5"));
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        SessionSettingsBody first = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        SessionSettingsBody raised = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: 6));
        await owner.WaitForAsync<SessionSettingsBody>(AgentMethods.Changed, static changed => changed is { SessionId: null, Agents: 6 });
        SessionSettingsBody own = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, Agents: 2));
        SessionListBody listed = await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        SessionSettingsBody following = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, FollowDefault: true));

        Assert.Equal((4, 4), (first.Agents, first.DefaultAgents));
        Assert.Equal((6, 6), (raised.Agents, raised.DefaultAgents));
        Assert.Equal((2, 6, 2, 0), (own.Agents, own.DefaultAgents, own.OwnAgents, own.Running));
        Assert.Equal((2, 0), (listed.Sessions.Single(one => one.SessionId == session.SessionId).Agents, listed.Sessions.Single(one => one.SessionId == session.SessionId).AgentsRunning));
        Assert.Equal((6, (int?)null), (following.Agents, following.OwnAgents));
        using JsonDocument stored = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(bench.Options.DataDirectory, "agents.json"), Ct));
        Assert.Equal(6, stored.RootElement.GetProperty("agents").GetInt32());
    }

    [Fact]
    public async Task A_limit_out_of_bounds_is_refused_and_an_automation_connection_reads_but_never_sets()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        string[] codes =
        [
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: 0)))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: 17)))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(FollowDefault: true)))).Code,
            (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: 2)))).Code,
        ];

        Assert.Equal([ErrorCodes.TextMalformed.Value, ErrorCodes.TextMalformed.Value, ErrorCodes.TextMalformed.Value, ErrorCodes.RoleNotPermitted.Value], codes);
        Assert.Equal(4, (await automation.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody())).Agents);
        Assert.False(File.Exists(Path.Combine(bench.Options.DataDirectory, "agents.json")));
    }

    [Fact]
    public async Task Ultra_is_offered_for_a_cloud_model_the_catalog_marks_and_is_absent_for_a_local_one()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("claude-sonnet-5-5"));
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        ModelListBody menu = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(session.SessionId));
        SessionSettingsBody on = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, Ultra: true));
        SessionInfoBody listed = (await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions.Single(one => one.SessionId == session.SessionId);
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody("local", session.SessionId));
        SessionSettingsBody local = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(session.SessionId));
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, Ultra: true)));

        Assert.True(menu.Models!.Single(static model => string.Equals(model.Id, "claude-sonnet-5-5", StringComparison.Ordinal)).Ultra);
        Assert.Null(menu.Models!.Single(static model => string.Equals(model.Id, "local", StringComparison.Ordinal)).Ultra);
        Assert.Equal((true, true), (on.Ultra, on.UltraOffered));
        Assert.True(listed.Ultra);

        // On a model of this PC the switch is not there at all, the limit is one agent, and turning it on is refused in plain words.
        Assert.Equal((null, null, 1), (local.Ultra, local.UltraOffered, local.Agents));
        Assert.Equal(ErrorCodes.PreconditionViolated.Value, refused.Code);
        Assert.Contains("your own computer", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(true, 1, false)]
    public async Task A_session_s_next_turn_is_given_its_limit_and_Ultra_only_where_it_is_offered(bool selfHosted, int inForce, bool ultra)
    {
        string data = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-agents-");
        try
        {
            ProviderProfile profile = selfHosted ? ProviderProfile.LocalDefault : ProviderProfile.AnthropicDefault;
            var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream("{}"u8.ToArray()), 404, "application/json")));
            var settings = new AgentSettings(data);
            var models = new SessionModels(new ModelCatalog(new ModelStore(data), profile), new KernelOptions(new byte[32]), egress, TimeProvider.System) { Agents = settings };
            SessionId session = SessionId.New(new Ag1.Testing.SequentialIdSource());
            settings.SetSession(session, 3, followDefault: false, ultra: true);

            KernelOptions options = await models.OptionsAsync(session, Ct);

            Assert.Equal((3, inForce, ultra, ultra), (options.Agents, options.AgentsInForce, options.Ultra, options.UltraInForce));
        }
        finally
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(data);
        }
    }
}
