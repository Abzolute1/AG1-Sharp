using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// What the Host keeps of a session's skills lasts as long as the session (2026-12-11): a Host runs for weeks, so the source each session is
/// given its skills through goes when the session is closed or deleted, where its model's choice goes too; a session loaded again is
/// given its skills again. A closed session is not opened again: resuming it leaves it closed, and it takes no prompt.
/// </summary>
public sealed class SkillSessionLifetimeTests : IDisposable
{
    private const int Many = 40;

    private readonly string _install = TestManifest.CreateFolder("ag1s-skill-lifetime-");

    public void Dispose() => TestManifest.DeleteFolder(_install);

    [Fact]
    public async Task Sessions_opened_and_ended_leave_nothing_kept()
    {
        await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(_install));
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        var sessions = new List<SessionInfoBody>();
        for (int at = 0; at < Many; at++)
        {
            sessions.Add(await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello."))));
        }

        int open = bench.Skills!.Shelves.Sessions;
        for (int at = 0; at < Many; at++)
        {
            // Half are closed, half deleted, which closes them first.
            if (at % 2 == 0)
            {
                await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(sessions[at].SessionId));
            }
            else
            {
                await owner.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(sessions[at].SessionId));
            }
        }

        Assert.Equal((Many, 0), (open, bench.Skills.Shelves.Sessions));
        await owner.DisposeAsync();
    }

    [Fact]
    public async Task A_session_loaded_again_after_others_ended_is_given_its_skills()
    {
        await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(_install));
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody kept = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello."), ModelScript.Say("Storyboard first.")));
        await owner.PromptAsync(kept.SessionId, "Hi.");
        for (int at = 0; at < Many; at++)
        {
            SessionInfoBody ended = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello.")));
            await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(ended.SessionId));
        }

        Assert.Equal(1, bench.Skills!.Shelves.Sessions);
        await owner.DisposeAsync();

        // A Host started again loads the session anew, from the journal, when it is next used; it is given its skills again.
        await bench.RestartAsync();
        Assert.Equal(0, bench.Skills!.Shelves.Sessions);
        TestClient again = (await bench.ConnectAsync()).ApproveEverything();
        await again.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(kept.SessionId));
        await again.PromptAsync(kept.SessionId, "/code-to-video a 20-second explainer of a hash map");

        Assert.Equal(1, bench.Skills.Shelves.Sessions);
        IReadOnlyList<ConversationTurnBody> turns = (await again.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(kept.SessionId, ConversationLimits.MaxTurns))).Turns;
        Assert.Equal(["code-to-video"], turns[^1].Skills!, StringComparer.Ordinal);
        await again.DisposeAsync();
    }
}
