using Ag1.Cli.Setup;

namespace Ag1.Setup.Tests.Support;

/// <summary>
/// What the install reports, with a hook at one point: when the hook's step begins (or, for the copy, once its count of files is in),
/// its action runs on the install's thread before the report goes on, as a user's click at that moment would.
/// </summary>
internal sealed class Paced(ISetupProgress inner, Paced.Hook hook) : ISetupProgress
{
    public void Began(SetupStep step, bool cancellable)
    {
        inner.Began(step, cancellable);
        if (step == hook.At && hook.AfterFiles == 0)
        {
            hook.Then();
        }
    }

    public void Copied(int done, int total)
    {
        inner.Copied(done, total);
        if (hook.At == SetupStep.CopyFiles && done == hook.AfterFiles)
        {
            hook.Then();
        }
    }

    public void Ended(SetupStep step, bool changed) => inner.Ended(step, changed);

    /// <summary>Where the hook runs, and what it does.</summary>
    /// <param name="At">The step.</param>
    /// <param name="AfterFiles">For the copy, after how many files; 0 for when the step begins.</param>
    /// <param name="Then">What it does.</param>
    internal sealed record Hook(SetupStep At, int AfterFiles, Action Then);
}
