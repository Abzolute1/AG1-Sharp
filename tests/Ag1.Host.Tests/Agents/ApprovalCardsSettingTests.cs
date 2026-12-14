using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Host.Agents;
using Ag1.Host.Providers;
using Ag1.Host.Tests.Support;
using Ag1.Kernel;
using Ag1.Testing.Providers;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Agents;

/// <summary>
/// The owner's "Approval cards" (their decision of 2026-12-13): Small until the owner chooses Full with <c>session.settings.set</c> and no
/// session; the choice is kept in <c>agents.json</c>, told to every subscriber, refused to an automation connection, to one session alone
/// and to a word it does not know, offered to no model tool, and read by every session's Kernel at its next question.
/// </summary>
public sealed class ApprovalCardsSettingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_alone_chooses_full_or_small_cards_and_it_is_kept_and_announced()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        SessionSettingsBody before = await owner.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        SessionSettingsBody full = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Full));
        await owner.WaitForAsync<SessionSettingsBody>(AgentMethods.Changed, static changed => changed is { SessionId: null, ApprovalCards: ApprovalCards.Full });
        HostCallException notOwner = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Small)));
        HostCallException oneSession = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session.SessionId, ApprovalCards: ApprovalCards.Small)));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: "tiny")));
        SessionSettingsBody read = await automation.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody());
        using (JsonDocument stored = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(bench.Options.DataDirectory, "agents.json"), Ct)))
        {
            Assert.Equal(ApprovalCards.Full, stored.RootElement.GetProperty("approvalCards").GetString());
        }

        SessionSettingsBody small = await owner.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Small));

        Assert.Null(before.ApprovalCards);
        Assert.Equal(ApprovalCards.Full, full.ApprovalCards);
        Assert.Equal(ApprovalCards.Full, read.ApprovalCards);
        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.TextMalformed.Value, ErrorCodes.TextMalformed.Value), (notOwner.Code, oneSession.Code, unknown.Code));
        Assert.Null(small.ApprovalCards);
    }

    [Fact]
    public void No_tool_a_model_is_offered_can_change_the_approval_cards()
    {
        foreach (ToolCatalogEntry entry in ToolCatalog.CreateDefault().Entries)
        {
            string offered = entry.Name + "\n" + entry.Description + "\n" + entry.InputSchema.GetRawText();
            Assert.DoesNotContain("approvalCards", offered, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("approval card", offered, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(AgentMethods.Set, offered, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_sessions_kernel_reads_the_cards_as_the_owner_set_them_now()
    {
        string data = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-approval-cards-");
        try
        {
            var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream("{}"u8.ToArray()), 404, "application/json")));
            KernelOptions host = AgentSettings.HostKernel(new byte[32], data, out AgentSettings settings);
            var models = new SessionModels(new ModelCatalog(new ModelStore(data), ProviderProfile.AnthropicDefault), host, egress, TimeProvider.System) { Agents = settings };
            SessionId session = SessionId.New(new Ag1.Testing.SequentialIdSource());

            KernelOptions options = await models.OptionsAsync(session, Ct);
            bool first = options.SmallApprovals!();
            settings.SetApprovalCards(ApprovalCards.Full);
            bool second = options.SmallApprovals!();
            bool reopened = new AgentSettings(data).SmallApprovals;

            Assert.Equal((true, false, false), (first, second, reopened));
        }
        finally
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(data);
        }
    }
}
