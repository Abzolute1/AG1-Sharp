using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>context.read</c>, <c>context.updated</c>, <c>context.mode.read</c>, <c>context.mode.set</c> and <c>context.mode.changed</c>
/// (context pass 2B): what a session's last request held, by kind, adding up exactly to what the gate let through; and the owner's
/// working-memory setting of a model and of a session, a session's own outranking its model's.
/// </summary>
public sealed class ContextReadTests
{
    [Fact]
    public async Task The_last_request_is_read_by_kind_its_kinds_add_up_and_each_compile_is_sent_as_an_event()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello.")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        ContextViewBody before = await automation.CallAsync<ContextReadBody, ContextViewBody>(ContextMethods.Read, new ContextReadBody(session.SessionId));

        await owner.WaitForAsync<ContextViewBody>(ContextMethods.Updated, updated => updated.SessionId == session.SessionId, owner.PromptAsync(session.SessionId, "Say hello."));
        ContextViewBody view = await automation.CallAsync<ContextReadBody, ContextViewBody>(ContextMethods.Read, new ContextReadBody(session.SessionId));

        Assert.False(before.Sent);
        Assert.Equal(0, before.InView);
        Assert.True(view.Sent);
        Assert.Equal(view.InView, view.SystemPrompt + view.Tools + view.McpTools + view.Memory + view.WorkingState + view.Messages + view.ToolResults);
        Assert.True(view.SystemPrompt > 0 && view.Tools > 0 && view.Messages > 0 && view.WorkingState > 0);
        Assert.Equal(Math.Max(0, view.Window - view.InView - view.Reserved), view.Free);
        Assert.True(view.Ceiling > view.LowWater && view.Reason.Length > 0);
        Assert.Null(view.LastRewrite);
        ContextViewBody sent = Assert.Single(owner.EventsOf<ContextViewBody>(ContextMethods.Updated), updated => updated.SessionId == session.SessionId);
        Assert.Equal(view, sent);
    }

    [Fact]
    public async Task A_sessions_own_setting_outranks_its_models_and_every_change_is_sent()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Unused.")));

        ContextModeBody fresh = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local", session.SessionId));
        ContextModeBody model = await owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("lean", Profile: "local"));
        ContextModeBody followed = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local", session.SessionId));
        ContextModeBody own = await owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("fixed", 40_000, SessionId: session.SessionId));
        ContextModeBody outranks = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local", session.SessionId));
        ContextModeBody cleared = await owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody(null, SessionId: session.SessionId));

        Assert.Equal(("auto", null, "default"), (fresh.Mode, fresh.Ceiling, fresh.From));
        Assert.Equal(("lean", "model"), (model.Mode, model.From));
        Assert.Equal(("lean", "model"), (followed.Mode, followed.From));
        Assert.Equal(("fixed", 40_000, "session"), (own.Mode, own.Ceiling, own.From));
        Assert.Equal(("fixed", "session"), (outranks.Mode, outranks.From));
        Assert.Equal(("auto", "default"), (cleared.Mode, cleared.From));
        await owner.WaitForAsync<ContextModeBody>(ContextMethods.ModeChanged, static changed => string.Equals(changed.Mode, "auto", StringComparison.Ordinal) && changed.SessionId is not null);
        Assert.Equal(3, owner.EventsOf<ContextModeBody>(ContextMethods.ModeChanged).Count);

        // A word that is none of the five, a ceiling without fixed, and a setting for both or neither are refused; an automation
        // connection may read and never set.
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("huge", Profile: "local")));
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("lean", 40_000, Profile: "local")));
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("lean")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        Assert.Equal("lean", (await automation.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local"))).Mode);
        await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("roomy", Profile: "local")));
    }
}
