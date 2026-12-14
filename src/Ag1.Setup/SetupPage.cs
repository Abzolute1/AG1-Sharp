namespace Ag1.Setup;

/// <summary>The pages of the setup window, one at a time.</summary>
internal enum SetupPage
{
    /// <summary>What will be installed, where, and how much room it takes; or why it cannot be.</summary>
    Welcome,

    /// <summary>The install's real steps, each as it happens.</summary>
    Installing,

    /// <summary>Installed: open AG1, open the guide.</summary>
    Done,

    /// <summary>Stopped by a failure: the plain reason, what was changed, what to do.</summary>
    Failed,

    /// <summary>Stopped by the person: what is left on the machine.</summary>
    Cancelled,
}
