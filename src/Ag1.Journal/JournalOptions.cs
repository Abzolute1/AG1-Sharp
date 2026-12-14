namespace Ag1.Journal;

/// <summary>What a writer records about itself when it opens an epoch.</summary>
/// <param name="HostPid">The process id of the writer.</param>
/// <param name="HostVersion">The version of the writer.</param>
public sealed record JournalOptions(int HostPid, string HostVersion)
{
    /// <summary>Options describing the current process.</summary>
    public static JournalOptions ForCurrentProcess(string hostVersion) => new(Environment.ProcessId, hostVersion);
}
