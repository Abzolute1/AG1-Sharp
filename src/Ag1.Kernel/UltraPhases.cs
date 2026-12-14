namespace Ag1.Kernel;

/// <summary>The steps of an Ultra turn, in their order.</summary>
public static class UltraPhases
{
    /// <summary>Read-only subagents map the task.</summary>
    public const string Scout = "scout";

    /// <summary>The parent writes the work items and their claims.</summary>
    public const string Plan = "plan";

    /// <summary>The work items are built, several at once.</summary>
    public const string Build = "build";

    /// <summary>A fresh subagent checks each finished item.</summary>
    public const string Verify = "verify";

    /// <summary>The parent puts the work together and reports.</summary>
    public const string Integrate = "integrate";
}
