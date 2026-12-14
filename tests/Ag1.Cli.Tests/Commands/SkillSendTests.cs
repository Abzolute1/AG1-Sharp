using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>/name</c> typed through <c>ag1s session send</c> (skills of 2026-12-10) behaves as in <c>ag1s run --prompt</c> and the desktop: an
/// enabled skill is placed by the harness and recorded with the trigger <c>owner</c>; a disabled one is refused with its one line, and
/// no turn runs.
/// </summary>
public sealed class SkillSendTests
{
    private const string Folded = "folded-description";

    [Fact]
    public async Task A_skill_invoked_through_session_send_is_placed_and_recorded_and_a_disabled_one_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(RepositoryPaths.Fixture("skills", Folded)));
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Invoked.")))).SessionId.ToString();

        (int refused, ScriptedTerminal disabled) = await SendAsync(bench, "session", "send", session, "--prompt", "/" + Folded + " please");
        await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody(Folded));
        (int sent, ScriptedTerminal invoked) = await SendAsync(bench, "session", "send", session, "--prompt", "/" + Folded + " please");

        Assert.Equal((ExitCodes.Failure, ExitCodes.Success), (refused, sent));
        Assert.Contains($"The skill {Folded} is not enabled. Enable it with 'ag1s skill enable {Folded}', then send the message again.", Assert.Single(disabled.Errors), StringComparison.Ordinal);
        Assert.Equal("Invoked.\n", invoked.Output);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        SkillLoaded loaded = Assert.Single(events.OfType<SkillLoaded>());
        Assert.Equal((Folded, SkillTriggers.Owner), (loaded.Name, loaded.Trigger));
        Assert.Single(events.OfType<TurnStarted>());
    }

    [Fact]
    public async Task A_skill_sent_after_the_harnesss_offer_goes_to_the_model_as_the_owners_words_and_starts_no_goal()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(RepositoryPaths.Fixture("skills", Folded)));
        await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody(Folded));
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody created = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Invoked.")));
        string[] criteria = [.. Enumerable.Range(1, 8).Select(static i => "Rule " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + " holds")];
        TurnResultBody offered = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(created.SessionId, "Build the store", criteria));

        (int sent, ScriptedTerminal invoked) = await SendAsync(bench, "session", "send", created.SessionId.ToString(), "--prompt", "/" + Folded + " please");

        Assert.Equal((0, ExitCodes.Success, "Invoked.\n"), (offered.Requests, sent, invoked.Output));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(OfferOrigins.Harness, Assert.Single(events.OfType<OfferMade>()).Origin);
        SkillLoaded loaded = Assert.Single(events.OfType<SkillLoaded>());
        Assert.Equal((Folded, SkillTriggers.Owner), (loaded.Name, loaded.Trigger));
        Assert.Empty(events.OfType<GoalStarted>());
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> SendAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
