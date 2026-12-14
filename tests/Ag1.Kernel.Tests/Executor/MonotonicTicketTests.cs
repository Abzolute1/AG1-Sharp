using Ag1.Contracts.Events;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// A ticket's life in the Kernel is measured on the monotonic clock (audit 2026-12-02 K10): a jump of the wall clock between its
/// issue and its use does not lapse it, while time that really passes does (shown by <c>ReceiptTests</c>).
/// </summary>
public sealed class MonotonicTicketTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_wall_clock_that_jumps_ahead_after_the_issue_does_not_lapse_the_ticket()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", """{"command":"Get-ChildItem"}""")), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        var clock = new JumpingClock(bench.Journal.Clock);
        bench.Time = clock;
        bench.WrapWriter = writer => new InterceptingWriter(writer, batch =>
        {
            if (batch.Events.Any(static one => string.Equals(one.Type, EventTypes.TicketIssued, StringComparison.Ordinal)))
            {
                // The machine's clock is set two minutes ahead; no time has passed.
                clock.Jump(TimeSpan.FromMinutes(2));
            }

            return Task.CompletedTask;
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TicketVoided>());
        Assert.Single(events.OfType<TicketConsumed>());
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "shell");
    }

    /// <summary>A clock whose wall time can be set ahead without its monotonic time moving.</summary>
    private sealed class JumpingClock(TimeProvider inner) : TimeProvider
    {
        private TimeSpan _ahead;

        public void Jump(TimeSpan ahead) => _ahead += ahead;

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + _ahead;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => inner.CreateTimer(callback, state, dueTime, period);
    }
}
