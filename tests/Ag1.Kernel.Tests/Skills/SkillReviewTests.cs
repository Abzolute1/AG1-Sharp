using Ag1.Contracts.Events;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The reviewer of a rigorous goal's work is given no skill (skills of 2026-12-10): while the goal's own session lists the skills, the
/// reviewer's requests hold no skills section and a read of one is refused there; nothing is recorded as loaded or suggested in either.
/// </summary>
public sealed class SkillReviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reviewer_is_shown_no_skill_and_cannot_read_one()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => ModelScript.Call(("s1", "read", """{"path":"skill:release-notes"}""")),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Call("read", """{"path":"lib/greet.js"}"""),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        bench.Options = bench.Options with { Skills = new ShelvedSkills().Add("release-notes", "---\nname: release-notes\ndescription: Writes release notes.\n---\nBody.\n").Shelf() };
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Contains("<skills>", model.Requests[0].Tail(), StringComparison.Ordinal);
        foreach (int reviewer in (int[])[1, 2, 3, 4, 5])
        {
            Assert.DoesNotContain("<skills>", model.Requests[reviewer].Tail(), StringComparison.Ordinal);
            Assert.DoesNotContain("applies to this request", model.Requests[reviewer].Tail(), StringComparison.Ordinal);
        }

        Assert.Contains(SkillRefusals.NoSkills, Assert.Single(model.Requests[2].ToolResults()).Content, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentSpawned spawned = Assert.Single(events.OfType<SubagentSpawned>());
        IReadOnlyList<EventPayload> child = await bench.EventsAsync(spawned.ChildSessionId);
        Assert.Empty(events.Concat(child).OfType<SkillLoaded>());
        Assert.Empty(child.OfType<SkillSuggested>());
    }
}
