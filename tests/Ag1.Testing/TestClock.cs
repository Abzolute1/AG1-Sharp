using Microsoft.Extensions.Time.Testing;

namespace Ag1.Testing;

/// <summary>The clock every test starts from. Tests advance it explicitly; nothing reads the wall clock.</summary>
public static class TestClock
{
    /// <summary>The instant at which a fresh test clock starts.</summary>
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Creates a clock set to <see cref="Start"/>.</summary>
    public static FakeTimeProvider Create() => new(Start);
}
