using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Skills;

/// <summary>
/// <c>conversation.read</c> names the skills each turn read (skills of 2026-12-10), for the desktop's open-book line: a skill the owner
/// invoked with <c>/name</c> and one the model read are each named once under their turn, in the order first loaded; a turn that read
/// none has no list, so a session without skills reads as before.
/// </summary>
public sealed class SkillConversationTests : IDisposable
{
    private readonly string _install = TestManifest.CreateFolder("ag1s-skill-read-");

    public void Dispose() => TestManifest.DeleteFolder(_install);

    [Fact]
    public async Task Each_turn_names_the_skills_it_read_once_and_a_turn_that_read_none_names_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(_install));
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Say("Storyboard first."),
            ModelScript.Call(("r1", "read", """{"path":"skill:code-to-video"}""")),
            ModelScript.Call(("r2", "read", """{"path":"skill:code-to-video"}""")),
            ModelScript.Say("Read twice."),
            ModelScript.Say("Hello.")));

        await owner.PromptAsync(session.SessionId, "/code-to-video a 20-second explainer of a hash map");
        await owner.PromptAsync(session.SessionId, "Look at the video skill again.");
        await owner.PromptAsync(session.SessionId, "Hi.");

        IReadOnlyList<ConversationTurnBody> turns = await ReadAsync(owner, session.SessionId);
        Assert.Equal(["code-to-video"], turns[0].Skills!, StringComparer.Ordinal);
        Assert.Equal(["code-to-video"], turns[1].Skills!, StringComparer.Ordinal);
        Assert.Null(turns[2].Skills);
        await owner.DisposeAsync();
    }

    [Fact]
    public async Task The_harness_offers_turn_names_no_skill_and_the_owners_skill_after_it_is_named_under_its_own_turn()
    {
        await using HostBench bench = await HostBench.StartAsync(bundledSkills: BundledInstall.Of(_install));
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Storyboard first.")));
        string[] criteria = [.. Enumerable.Range(1, 8).Select(static i => "Rule " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " holds")];

        TurnResultBody offered = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", criteria));
        await owner.PromptAsync(session.SessionId, "/code-to-video a 20-second explainer of a hash map");

        IReadOnlyList<ConversationTurnBody> turns = await ReadAsync(owner, session.SessionId);
        Assert.Equal(0, offered.Requests);
        Assert.Equal(Ag1.Contracts.Events.OfferOrigins.Harness, turns[0].Offer!.Origin);
        Assert.Null(turns[0].Skills);
        Assert.Equal(["code-to-video"], turns[1].Skills!, StringComparer.Ordinal);
        Assert.NotEqual(true, turns[1].UnderGoal);
        await owner.DisposeAsync();
    }

    private static async Task<IReadOnlyList<ConversationTurnBody>> ReadAsync(TestClient client, SessionId session) =>
        (await client.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session, ConversationLimits.MaxTurns))).Turns;
}
