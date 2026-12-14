using System.Buffers.Binary;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The start's greeting lines (the owner's of 2026-12-12), one list for each part of the day by the local hour: morning 05:00 to 11:59,
/// afternoon 12:00 to 17:59, evening 18:00 to 22:59, night 23:00 to 04:59; and lines for particular days, which join the list only on
/// their day and part of the day. One line is picked at random when the start is shown, never one of the last few shown
/// (<see cref="GreetingHistory"/>). Edit the lines freely; every line must be true whenever its part of the day can show it.
/// </summary>
public static class Greetings
{
    public static IReadOnlyList<string> Morning { get; } =
    [
        "Morning. What are we building?",
        "Good morning. Where do we start?",
        "Early start. What's first?",
        "Morning. Coffee first, or straight to it?",
        "A new day. What needs doing?",
        "Morning. What's the plan?",
        "Up and running. What's on the list?",
        "Good morning. What shall we get done?",
        "Fresh start. What are we tackling?",
        "Morning. Pick one thing, and let's begin.",
        "Good morning. What's the first job?",
        "Good morning. What did we leave unfinished?",
    ];

    public static IReadOnlyList<string> Afternoon { get; } =
    [
        "Afternoon. What's next?",
        "Back at it. What needs doing?",
        "Good afternoon. What are we working on?",
        "Afternoon. Pick up where we left off?",
        "Halfway through the day. What's left?",
        "Afternoon. What needs a second look?",
        "Good afternoon. What's the next piece?",
        "Still going. What's on the bench?",
        "Afternoon. What can we finish before evening?",
        "Midday's passed. What are we building?",
        "Good afternoon. Where were we?",
        "Afternoon. What's worth doing well today?",
    ];

    public static IReadOnlyList<string> Evening { get; } =
    [
        "Evening. One more thing?",
        "Good evening. What's on your mind?",
        "Evening. What shall we finish today?",
        "Evening shift. What are we making?",
        "Winding down, or just getting started?",
        "Evening. What's left on the list?",
        "Good evening. What are we building tonight?",
        "Evening. Something small, or something big?",
        "The day's done. What's the side project?",
        "Good evening. Where do we pick up?",
        "Evening. What would be good to have done by morning?",
        "Evening. What's the idea?",
    ];

    public static IReadOnlyList<string> Night { get; } =
    [
        "Still up? Let's make it count.",
        "Night owl hours. What are we fixing?",
        "Burning the midnight oil?",
        "Late one. What can't wait until morning?",
        "The quiet hours. What are we building?",
        "Hello, night owl. What's the plan?",
        "Deep into the night. What's keeping you up?",
        "Everyone else is asleep. What are we making?",
        "Late night. One last thing?",
        "Night shift. Where do we start?",
        "Can't sleep, or won't? What are we working on?",
        "The best ideas come late. What's yours?",
    ];

    /// <summary>The lines of particular days: each joins its part of the day's list on its day only.</summary>
    public static IReadOnlyList<(DayOfWeek Day, DayPart Part, string Line)> Days { get; } =
    [
        (DayOfWeek.Monday, DayPart.Morning, "Monday morning. What's first this week?"),
        (DayOfWeek.Friday, DayPart.Afternoon, "Friday afternoon. What do we wrap up?"),
        (DayOfWeek.Friday, DayPart.Evening, "Friday evening. Anything to finish before the weekend?"),
        (DayOfWeek.Saturday, DayPart.Morning, "Weekend project?"),
        (DayOfWeek.Saturday, DayPart.Afternoon, "Weekend project?"),
        (DayOfWeek.Saturday, DayPart.Evening, "Weekend project?"),
        (DayOfWeek.Saturday, DayPart.Morning, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Saturday, DayPart.Afternoon, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Saturday, DayPart.Evening, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Sunday, DayPart.Morning, "Weekend project?"),
        (DayOfWeek.Sunday, DayPart.Afternoon, "Weekend project?"),
        (DayOfWeek.Sunday, DayPart.Evening, "Weekend project?"),
        (DayOfWeek.Sunday, DayPart.Morning, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Sunday, DayPart.Afternoon, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Sunday, DayPart.Evening, "The weekend. What are we tinkering with?"),
        (DayOfWeek.Sunday, DayPart.Evening, "Sunday evening. Getting a head start?"),
    ];

    /// <summary>The part of the day <paramref name="hour"/> (0 to 23, local) falls in.</summary>
    public static DayPart PartOf(int hour) => hour switch
    {
        >= 5 and < 12 => DayPart.Morning,
        >= 12 and < 18 => DayPart.Afternoon,
        >= 18 and < 23 => DayPart.Evening,
        _ => DayPart.Night,
    };

    /// <summary>The lines that may show at the local time <paramref name="now"/>: its part of the day's, and its day's for that part.</summary>
    public static IReadOnlyList<string> For(DateTimeOffset now)
    {
        DayPart part = PartOf(now.Hour);
        IReadOnlyList<string> lines = part switch
        {
            DayPart.Morning => Morning,
            DayPart.Afternoon => Afternoon,
            DayPart.Evening => Evening,
            _ => Night,
        };
        return [.. lines, .. Days.Where(day => day.Day == now.DayOfWeek && day.Part == part).Select(static day => day.Line)];
    }

    /// <summary>
    /// One line for the local time <paramref name="now"/>, picked with <paramref name="random"/> from those not among
    /// <paramref name="recent"/>; when every line is recent, any but the last shown.
    /// </summary>
    public static string Pick(DateTimeOffset now, IRandomSource random, IReadOnlyList<string> recent)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(recent);
        IReadOnlyList<string> lines = For(now);
        string[] fresh = [.. lines.Where(line => !recent.Contains(line, StringComparer.Ordinal))];
        if (fresh.Length == 0)
        {
            fresh = [.. lines.Where(line => recent.Count == 0 || !string.Equals(line, recent[^1], StringComparison.Ordinal))];
        }

        Span<byte> bytes = stackalloc byte[4];
        random.Fill(bytes);
        return fresh[(int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes) % (uint)fresh.Length)];
    }
}
