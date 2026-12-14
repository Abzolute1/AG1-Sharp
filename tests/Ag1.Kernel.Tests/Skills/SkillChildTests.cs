using Ag1.Contracts.Events;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// A subagent is given no skill (skills of 2026-12-10): its requests list none and a read of one is refused, while its parent's list
/// them; a skill the parent read is not recorded for the child.
/// </summary>
public sealed class SkillChildTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_child_is_shown_no_skill_and_cannot_read_one()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("t1", "task", """{"profile":"explore","prompt":"Find the release notes skill."}""")),
            _ => ModelScript.Call(("c1", "read", """{"path":"skill:release-notes"}""")),
            _ => ModelScript.Say("No skill here."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Options = bench.Options with { Skills = new ShelvedSkills().Add("release-notes", "---\nname: release-notes\ndescription: N.\n---\nBody.\n").Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Use a child.", Ct);

        Assert.Contains("<skills>", model.Requests[0].Tail(), StringComparison.Ordinal);
        Assert.DoesNotContain("<skills>", model.Requests[1].Tail(), StringComparison.Ordinal);
        Assert.DoesNotContain("<skills>", model.Requests[2].Tail(), StringComparison.Ordinal);
        Assert.Contains(SkillRefusals.NoSkills, Assert.Single(model.Requests[2].ToolResults()).Content, StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>());
    }
}
