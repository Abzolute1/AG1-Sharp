using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The repetition guard reads a call's target as the catalog prepared it (dev run of 2026-12-10): a path the catalog
/// forgives (<c>.</c>, <c>/</c>, <c>ws://</c>, <c>./src</c>, <c>src/</c>, an absolute path below the root) is not refused
/// for an identity that could not be read, and the spellings of one target are one key, so the third call is still blocked.
/// </summary>
public sealed class RepetitionGuardSpellingTests
{
    private const string Root = @"C:\work\app";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Goal => new("List the work", [], GoalMode.Direct);

    [Fact]
    public async Task The_root_spelled_three_ways_runs_twice_and_is_blocked_a_third_time_as_one_call()
    {
        var model = new ReactiveModel(
            _ => Call("ls", """{"path":"."}"""),
            _ => Call("ls", """{"path":"/"}"""),
            _ => Call("ls", """{"path":"ws://"}"""),
            _ => ModelScript.Say("Listed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, model);

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.PathIoFailed.Value, StringComparison.Ordinal));
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => call.Tool is "ls"));
        Assert.Equal(2, events.OfType<GuardObserved>().Count());
        GuardBlocked blocked = Assert.Single(events.OfType<GuardBlocked>());
        Assert.Equal(events.OfType<GuardObserved>().First().ArgsDigest, blocked.ArgsDigest);
        Assert.Contains("This ls call already ran twice", Result(model, 3), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("./src", "src/", @"C:\\work\\app\\src")]
    [InlineData("src", "ws:/src", "C:/work/app/src/")]
    public async Task A_folder_spelled_three_ways_runs_twice_and_is_blocked_a_third_time_as_one_call(string first, string second, string third)
    {
        var model = new ReactiveModel(
            _ => Call("ls", "{\"path\":\"" + first + "\"}"),
            _ => Call("ls", "{\"path\":\"" + second + "\"}"),
            _ => Call("ls", "{\"path\":\"" + third + "\"}"),
            _ => ModelScript.Say("Listed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await StartAsync(bench, model);

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.PathIoFailed.Value, StringComparison.Ordinal));
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => call.Tool is "ls"));
        Assert.Single(events.OfType<GuardBlocked>());
        Assert.Contains("This ls call of 'src' already ran twice", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_spelled_another_way_is_watched_as_that_file()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"./notes.md"}"""),
            _ => Call("read", """{"path":"C:/work/app/notes.md"}"""),
            _ =>
            {
                bench.Tools.Files["notes.md"] = "# Notes, edited\n";
                return Call("read", """{"path":"ws:/notes.md"}""");
            },
            _ => ModelScript.Say("Read."));
        SessionActor session = await StartAsync(bench, model);

        await session.StartGoalAsync(Goal, Ct);

        // Three spellings are one key; the target is the file's identity, which its change moved.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events.OfType<OpFailed>(), static failed => string.Equals(failed.ErrorCode, ErrorCodes.PathIoFailed.Value, StringComparison.Ordinal));
        GuardObserved[] observed = [.. events.OfType<GuardObserved>()];
        Assert.Equal(3, observed.Length);
        Assert.Equal(observed[0].TargetRevision, observed[1].TargetRevision);
        Assert.NotEqual(observed[1].TargetRevision, observed[2].TargetRevision);
        Assert.Single(observed.Select(static one => one.ArgsDigest).Distinct());
        Assert.Empty(events.OfType<GuardBlocked>());
        Assert.Equal(3, bench.Tools.ToolCalls.Count(static call => call.Tool is "read"));
        Assert.All(bench.Tools.Calls.Where(static call => call.Tool is "identity"), static call => Assert.Equal("""{"path":"notes.md"}""", System.Text.Encoding.UTF8.GetString(call.ArgsCanonical.Span)));
    }

    private static async Task<SessionActor> StartAsync(KernelBench bench, ReactiveModel model)
    {
        bench.ModelOverride = model;
        bench.Catalog = ToolCatalog.CreateDefault().ForWorkspace(Root);
        bench.Tools.Files["notes.md"] = "# Notes\n";
        bench.Tools.Files["src/a.cs"] = "class A;\n";
        await bench.SetModeAsync(SessionMode.Autonomous);
        return await bench.StartSessionAsync();
    }
}
