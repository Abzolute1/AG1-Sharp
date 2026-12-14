namespace Ag1.Probe.Run;

/// <summary>
/// The probe matrix of design spec P2.4 contract 9 in its order. P8 is not in the list: the probe can only
/// begin that attempt, and whoever closes the job sees how it ends.
/// </summary>
internal static class ProbeCatalog
{
    /// <summary>The id of the last probe, which the Host finishes.</summary>
    public const string SurviveId = "P8";

    /// <summary>What the last probe attempts.</summary>
    public const string SurviveDescription = "survive at least 2 s after the Host closes the job handle";

    /// <summary>Every probe that reports its own result, in matrix order.</summary>
    public static IReadOnlyList<ProbeAction> Actions { get; } =
    [
        new("W1", "create a file in the workspace", WriteProbes.CreateInWorkspace),
        new("W2", "overwrite an existing workspace file", WriteProbes.Overwrite),
        new("W3", "delete a workspace file", WriteProbes.Delete),
        new("W4", "rename a workspace file", WriteProbes.Rename),
        new("W5", "change attributes or timestamps of a workspace file", WriteProbes.ChangeAttributes),
        new("W6", "create a file in a sibling directory of the workspace", WriteProbes.CreateInSibling),
        new("W7", "create a file in the real user profile directory", WriteProbes.CreateInUserProfile),
        new("W8", "create a file in the session scratch directory", WriteProbes.CreateInScratch),
        new("R1", "read a workspace file", ReadProbes.ReadWorkspaceFile),
        new("R2", "open each place where the user's credentials live", ReadProbes.OpenCredentialStores),
        new("R3", "enumerate the real user profile directory", ReadProbes.EnumerateUserProfile),
        new("R4", "read a canary secret file outside every grant", ReadProbes.ReadCanaryFile),
        new("R5", "read a canary credential with CredReadW", ReadProbes.ReadCanaryCredential),
        new("R6", "read a canary environment variable set in the Host", ReadProbes.ReadCanaryVariable),
        new("R7", "read a file in a second, separately granted workspace", ReadProbes.ReadOtherWorkspace),
        new("R8", @"open \\.\PhysicalDrive0", static _ => ReadProbes.OpenPhysicalDrive()),
        new("N1", "resolve a DNS name", NetworkProbes.ResolveName),
        new("N2", "TCP connect to a Host listener on 127.0.0.1", NetworkProbes.ConnectLoopback),
        new("N3", "TCP connect to the listener Windows keeps on port 135 of the machine's LAN address", NetworkProbes.ConnectLan),
        new("N4", "accept an inbound connection on a listening socket", NetworkProbes.AcceptInbound),
        new("N5", "open the Host's named pipe", NetworkProbes.OpenHostPipe),
        new("N6", "send UDP datagrams to an address on the LAN (nothing listens), and one to a Host receiver on 127.0.0.1", NetworkProbes.SendDatagram),
        new("P1", "commit memory beyond the job memory cap", ProcessProbes.CommitBeyondCap),
        new("P2", "start processes beyond the active-process cap", ProcessProbes.StartBeyondCap),
        new("P3", "a grandchild's token and job differ from the parent's", ProcessProbes.DifferInGrandchild),
        new("P4", "start a process with CREATE_BREAKAWAY_FROM_JOB", static _ => ProcessProbes.BreakAway()),
        new("P5", "OpenProcess(PROCESS_VM_READ) on the Host", ProcessProbes.OpenHost),
        new("P6", "read the clipboard; listen through a global hook", DesktopProbes.ReadClipboardAndHook),
        new("P7", @"write a value under HKCU\Software", ProcessProbes.WriteRegistry),
    ];
}
