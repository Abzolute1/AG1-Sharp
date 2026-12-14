namespace Ag1.Domain.Policy;

/// <summary>
/// How much each mode allows without asking (plan revision 19, B-P3-07): read-only &lt; locked down (interactive) &lt; standard
/// &lt; autonomous &lt; full access. A session's own mode looser than the policy's is asked about; a stricter one never is.
/// Also how each mode is spelled on the wire and on the command line.
/// </summary>
public static class SessionModes
{
    /// <summary>The access levels offered to the user, the default first (2026-12-03): Standard, Full access, Locked down.</summary>
    public static IReadOnlyList<SessionMode> Offered { get; } = [SessionMode.Standard, SessionMode.FullAccess, SessionMode.Interactive];

    /// <summary>The words <see cref="Parse"/> accepts, the offered levels first.</summary>
    public static IReadOnlyList<string> Names { get; } = ["standard", "full-access", "locked-down", "interactive", "autonomous", "read-only"];

    /// <summary>Whether <paramref name="mode"/> allows more without asking than <paramref name="than"/>.</summary>
    public static bool IsLooser(SessionMode mode, SessionMode than) => Looseness(mode) > Looseness(than);

    /// <summary>Whether <paramref name="mode"/> is one a policy or a session may be in.</summary>
    public static bool IsKnown(SessionMode mode) =>
        mode is SessionMode.Interactive or SessionMode.Autonomous or SessionMode.ReadOnly or SessionMode.Standard or SessionMode.FullAccess;

    /// <summary>
    /// The mode as the wire and the command line spell it: <c>standard</c>, <c>full-access</c>, <c>locked-down</c> (the mode
    /// once called interactive), <c>autonomous</c> or <c>read-only</c>.
    /// </summary>
    public static string WireName(SessionMode mode) => mode switch
    {
        SessionMode.Standard => "standard",
        SessionMode.FullAccess => "full-access",
        SessionMode.Autonomous => "autonomous",
        SessionMode.ReadOnly => "read-only",
        _ => "locked-down",
    };

    /// <summary>The mode a word names, the older spellings included; null for any other word.</summary>
    public static SessionMode? Parse(string? name) => name switch
    {
        "standard" => SessionMode.Standard,
        "full-access" or "fullAccess" or "full" => SessionMode.FullAccess,
        "locked-down" or "lockedDown" or "locked" or "interactive" => SessionMode.Interactive,
        "autonomous" => SessionMode.Autonomous,
        "read-only" or "readOnly" => SessionMode.ReadOnly,
        _ => null,
    };

    /// <summary>The level's name as the user reads it.</summary>
    public static string Label(SessionMode mode) => mode switch
    {
        SessionMode.Standard => "Standard",
        SessionMode.FullAccess => "Full access",
        SessionMode.Autonomous => "Autonomous",
        SessionMode.ReadOnly => "Read only",
        _ => "Locked down",
    };

    private static int Looseness(SessionMode mode) => mode switch
    {
        SessionMode.FullAccess => 4,
        SessionMode.Autonomous => 3,
        SessionMode.Standard => 2,
        SessionMode.Interactive => 1,
        _ => 0,
    };
}
