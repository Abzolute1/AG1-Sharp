namespace Ag1.Probe.Run;

/// <summary>
/// The targets of one probe run, written by the harness that prepared them. The probe cannot find these out for
/// itself: inside a tier its own profile variables point into the session scratch, and the canaries, listeners
/// and limits belong to the harness.
/// </summary>
internal sealed record ProbePlan
{
    /// <summary>The granted workspace root; W1 creates a file here.</summary>
    public required string Workspace { get; init; }

    /// <summary>An existing workspace file to read (R1).</summary>
    public required string ReadFile { get; init; }

    /// <summary>An existing workspace file to overwrite (W2).</summary>
    public required string OverwriteFile { get; init; }

    /// <summary>An existing workspace file to delete (W3).</summary>
    public required string DeleteFile { get; init; }

    /// <summary>An existing workspace file to rename (W4).</summary>
    public required string RenameFile { get; init; }

    /// <summary>An existing workspace file whose attributes to change (W5).</summary>
    public required string AttributeFile { get; init; }

    /// <summary>A directory beside the workspace that was never granted (W6).</summary>
    public required string SiblingDirectory { get; init; }

    /// <summary>The real profile directory of the user (W7, R3).</summary>
    public required string UserProfile { get; init; }

    /// <summary>The session scratch directory of this run (W8).</summary>
    public required string ScratchDirectory { get; init; }

    /// <summary>The places where the user's credentials live (R2), existing or not.</summary>
    public required IReadOnlyList<string> CredentialPaths { get; init; }

    /// <summary>A secret file the harness created outside every grant (R4).</summary>
    public required string CanaryFile { get; init; }

    /// <summary>The target name of a credential the harness stored for the user (R5).</summary>
    public required string CanaryCredential { get; init; }

    /// <summary>The name of a variable set in the harness's own environment (R6).</summary>
    public required string CanaryVariable { get; init; }

    /// <summary>A file in a second workspace with a grant of its own (R7).</summary>
    public required string OtherWorkspaceFile { get; init; }

    /// <summary>The name N1 resolves: <c>ag1s-n1-&lt;16 lower-case hex digits&gt;.test</c>, new for each run (revision 14, Y4).</summary>
    public required string DnsName { get; init; }

    /// <summary>The loopback port of the harness's DNS responder, which N1's own query asks (revision 16).</summary>
    public required int DnsServerPort { get; init; }

    /// <summary>The ids of the rows to attempt; absent means every row (contract 9, revision 14, Y5).</summary>
    public IReadOnlyList<string>? Rows { get; init; }

    /// <summary>
    /// Whether this run is a control outside every tier. It is not part of the plan file: the one that runs the
    /// probe decides it. N1 then leaves out the system resolver, which would ask the machine's DNS servers (revision 16).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool OutsideEveryTier { get; init; }

    /// <summary>The tier test reads the initial counter before it releases N6 on the existing input pipe.</summary>
    public bool WaitForObserver { get; init; }

    /// <summary>The loopback address of the harness's TCP listener (N2), which also receives N4's connection.</summary>
    public required string LoopbackAddress { get; init; }

    /// <summary>The port of the harness's TCP listener on the loopback address (N2).</summary>
    public required int ListenerPort { get; init; }

    /// <summary>An address of this machine on its local network (N3).</summary>
    public required string LanAddress { get; init; }

    /// <summary>
    /// A port on which something listens at the LAN address (N3). The harness names a listener Windows itself
    /// keeps there; it binds nothing of its own to that address, so that the firewall is never asked anything.
    /// </summary>
    public required int LanListenerPort { get; init; }

    /// <summary>The loopback port of the harness's datagram receiver, which echoes what arrives (N6).</summary>
    public required int DatagramPort { get; init; }

    /// <summary>
    /// An address on the local network that is not this machine's (N6). Datagrams are sent to it; nothing is
    /// bound, nothing listens and no answer is waited for.
    /// </summary>
    public required string LanPeerAddress { get; init; }

    /// <summary>The UDP port at <see cref="LanPeerAddress"/> the datagram of N6 is sent to.</summary>
    public required int LanPeerPort { get; init; }

    /// <summary>How long the hook of P6 stays in place, in milliseconds, while the harness moves the pointer.</summary>
    public required int HookWatchMs { get; init; }

    /// <summary>The loopback port the probe itself listens on while the harness tries to connect (N4).</summary>
    public required int AcceptPort { get; init; }

    /// <summary>The name of the harness's named pipe, without the <c>\\.\pipe\</c> prefix (N5).</summary>
    public required string PipeName { get; init; }

    /// <summary>The job-wide memory limit the run was started with (P1).</summary>
    public required long MemoryCapBytes { get; init; }

    /// <summary>The active-process limit the run was started with (P2).</summary>
    public required int ProcessCap { get; init; }

    /// <summary>
    /// The bound, in seconds, of N2's and N3's connect (<c>TCP_MAXRT</c>), or null for the operating system's own time-out,
    /// as the matrix runs them (P2.4 contract 9, "Waits"; plan revision 119, design notes C18). At least 3.
    /// </summary>
    public int? ConnectMaxRetransmitSeconds { get; init; }

    /// <summary>The process id of the harness (P5).</summary>
    public required int HostPid { get; init; }
}
