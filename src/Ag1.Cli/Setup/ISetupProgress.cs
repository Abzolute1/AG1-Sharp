namespace Ag1.Cli.Setup;

/// <summary>
/// What an install is doing, as it does it: told by <see cref="SetupRun"/> to whoever shows it (the setup window), from the same code
/// <c>ag1s setup install</c> runs. Calls come on the thread the install runs on.
/// </summary>
internal interface ISetupProgress
{
    /// <summary>
    /// <paramref name="step"/> began. <paramref name="cancellable"/> says whether a cancel is still honoured from here: until the copy
    /// of a first installation is over (its files are then removed again), and never once an earlier installation's files are being
    /// replaced, since stopping there would leave neither version whole.
    /// </summary>
    void Began(SetupStep step, bool cancellable);

    /// <summary>One more file of <paramref name="total"/> was copied.</summary>
    void Copied(int done, int total);

    /// <summary><paramref name="step"/> ended; <paramref name="changed"/> is false when there was nothing to do (the <c>PATH</c> already had it).</summary>
    void Ended(SetupStep step, bool changed);
}
