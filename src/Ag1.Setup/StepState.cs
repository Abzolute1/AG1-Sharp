namespace Ag1.Setup;

/// <summary>Where one step of the install stands.</summary>
internal enum StepState
{
    /// <summary>Not begun.</summary>
    Waiting,

    /// <summary>Under way now.</summary>
    Running,

    /// <summary>Done, and it changed the machine (or, for a check, it passed).</summary>
    Done,

    /// <summary>Done with nothing to change: the <c>PATH</c> already had the folder.</summary>
    Unchanged,

    /// <summary>Never begun: the install stopped before it, or the release did not need it.</summary>
    Skipped,

    /// <summary>The step the install failed at.</summary>
    Failed,

    /// <summary>Begun, then undone: a first installation's copy, removed again on cancel or failure.</summary>
    Removed,
}
