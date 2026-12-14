namespace Ag1.Domain.Containment;

/// <summary>How a granted toolchain directory becomes readable to contained processes (audit 2026-12-02, T1).</summary>
public enum ToolchainAccess
{
    /// <summary>One inheritable read-and-execute entry for the toolchain capability is added, and removed again on revoke.</summary>
    AccessEntry = 0,

    /// <summary>
    /// Nothing is changed: the directory, under Program Files, already lets every container read and execute it and
    /// everything below it (through <c>ALL APPLICATION PACKAGES</c> or the toolchain capability). The grant only records
    /// it and puts it on the search path.
    /// </summary>
    AlreadyReadable = 1,
}
