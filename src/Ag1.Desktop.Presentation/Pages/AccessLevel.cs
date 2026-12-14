namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One choice of the access menu under the input (plan revision 88, C33; v11, stage D). Plan and Goal are the window's own: Plan sends
/// the next message as a plan-first goal, Goal as a goal that works at once (plan revision 165, row D-P8-87). The others are the policy's modes, changed through <c>policy.set</c>, which the Host asks about in
/// the approval sheet. The menu is made from data: it offers the modes the Host offers, each under an honest name and one line of what
/// it does, so the levels the owner decided (Standard, Full access, Locked down) appear when the Host offers them, and a level that
/// would do nothing is never offered.
/// </summary>
/// <param name="Key">The choice's key: <c>plan</c>, <c>goal</c>, or the policy's mode as the wire spells it.</param>
/// <param name="Label">What the menu shows.</param>
/// <param name="Description">One line of what it does.</param>
public sealed record AccessLevel(string Key, string Label, string Description)
{
    /// <summary>The key of Plan.</summary>
    public const string PlanKey = "plan";

    /// <summary>The key of Goal.</summary>
    public const string GoalKey = "goal";

    /// <summary>
    /// Every level the app can name, Plan and Goal last; only those the Host offers are shown. The Host's three levels come as Settings lists
    /// them (the polish pass of 2026-12-03): Standard, the default, first, then Full access, then Locked down; an older Host's modes the
    /// strictest first.
    /// </summary>
    public static IReadOnlyList<AccessLevel> All { get; } =
    [
        new("standard", "Standard", "Works freely in this folder and on the web; asks before running with your rights"),
        new("full-access", "Full access", "Runs as you and never asks, except posting as you"),
        new("locked-down", "Locked down", "Asks before every change and command"),
        new("read-only", "Read only", "Reads and searches, changes nothing"),
        new("interactive", "Ask for permission", "Asks before edits, commands and the web"),
        new("autonomous", "Act without asking", "Edits and runs commands; asks for new sites"),
        new(PlanKey, "Plan", "Nothing changes until you approve a plan"),
        new(GoalKey, "Goal", "Keeps working until it is done or its budget runs out"),
    ];

    /// <summary>The policy's modes the Host has today, as the wire spells them.</summary>
    public static IReadOnlyList<string> HostModes { get; } = ["interactive", "autonomous", "read-only"];

    /// <summary>What the menu offers today: the Host's modes under their names, then Plan and Goal.</summary>
    public static IReadOnlyList<AccessLevel> Offered { get; } = For(HostModes);

    /// <summary>Whether choosing it changes the policy, rather than the next message.</summary>
    public bool IsMode => !string.Equals(Key, PlanKey, StringComparison.Ordinal) && !string.Equals(Key, GoalKey, StringComparison.Ordinal);

    /// <summary>The key of Full access, which is confirmed once before it is first chosen.</summary>
    public const string FullAccessKey = "full-access";

    /// <summary>What the one confirmation before Full access is first chosen says (the owner's words of 2026-12-03).</summary>
    public const string FullAccessWarning = "Commands may run with your own rights, outside the sandbox. Everything is still recorded and can be stopped.";

    /// <summary>Whether choosing it needs the one-time confirmation first.</summary>
    public bool NeedsConfirmation => string.Equals(Key, FullAccessKey, StringComparison.Ordinal);

    /// <summary>The automation id of its menu item.</summary>
    public string AutomationId => "composer.access." + Key;

    /// <summary>The levels the menu offers when the Host offers <paramref name="modes"/>: those the app can name, in its order, then Plan and Goal.</summary>
    public static IReadOnlyList<AccessLevel> For(IEnumerable<string> modes)
    {
        ArgumentNullException.ThrowIfNull(modes);
        HashSet<string> offered = [.. modes];
        return [.. All.Where(level => !level.IsMode || offered.Contains(level.Key))];
    }

    /// <summary>The label the chip shows: Plan while it is chosen, else the policy's mode; empty when neither is known.</summary>
    public static string LabelOf(string mode, bool plan) => LabelOf(mode, plan ? PlanKey : null);

    /// <summary>
    /// The label the chip shows: Plan or Goal while one arms the next message (<paramref name="next"/>, its key), else the policy's
    /// mode; empty when neither is known.
    /// </summary>
    public static string LabelOf(string mode, string? next) =>
        All.FirstOrDefault(level => string.Equals(level.Key, next ?? mode, StringComparison.Ordinal))?.Label ?? string.Empty;
}
