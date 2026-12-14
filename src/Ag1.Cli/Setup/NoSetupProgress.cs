namespace Ag1.Cli.Setup;

/// <summary>Progress nobody watches: the command's.</summary>
internal sealed class NoSetupProgress : ISetupProgress
{
    /// <summary>The one instance.</summary>
    public static NoSetupProgress Instance { get; } = new();

    public void Began(SetupStep step, bool cancellable)
    {
    }

    public void Copied(int done, int total)
    {
    }

    public void Ended(SetupStep step, bool changed)
    {
    }
}
