using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// What a sandboxed install reports, held and failed as the sandbox says (<see cref="SetupSandbox.Hold"/>, <see cref="SetupSandbox.Fail"/>),
/// then passed on. A hold waits, on the install's own worker thread, for the rig's named event; a <c>copy</c> failure is the error
/// Windows gives for a file in use, raised once three files are copied, inside the copy, as a real one would be.
/// </summary>
internal sealed class SandboxPacer(SetupSandbox sandbox, ISetupProgress inner) : ISetupProgress
{
    private static readonly TimeSpan HoldLimit = TimeSpan.FromMinutes(2);

    public void Began(SetupStep step, bool cancellable)
    {
        inner.Began(step, cancellable);
        if (string.Equals(sandbox.Hold, step.ToString(), StringComparison.Ordinal))
        {
            Wait();
        }
    }

    public void Copied(int done, int total)
    {
        inner.Copied(done, total);
        if (string.Equals(sandbox.Hold, $"{nameof(SetupStep.CopyFiles)}:{done}", StringComparison.Ordinal))
        {
            Wait();
        }

        if (done == 3 && string.Equals(sandbox.Fail, "copy", StringComparison.Ordinal))
        {
            throw new IOException("The process cannot access the file 'ag1s-host.exe' because it is being used by another process.");
        }

        if (done == 3 && string.Equals(sandbox.Fail, "long", StringComparison.Ordinal))
        {
            const string Opening = "The process cannot access the file because it is being used by another process: ";
            string path = string.Concat(Enumerable.Repeat(@"\a-folder-of-some-depth", 30));
            throw new IOException((Opening + "C:" + path)[..SetupSandbox.LongReason]);
        }
    }

    public void Ended(SetupStep step, bool changed) => inner.Ended(step, changed);

    private void Wait()
    {
        if (string.IsNullOrEmpty(sandbox.Go))
        {
            return;
        }

        using var go = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, sandbox.Go);
        _ = go.WaitOne(HoldLimit);
    }
}
