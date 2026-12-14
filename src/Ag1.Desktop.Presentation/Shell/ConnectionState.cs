namespace Ag1.Desktop.Presentation.Shell;

/// <summary>Where the shell's connection to the Host stands; each has its own designed view (contract 9 (h)).</summary>
public enum ConnectionState
{
    /// <summary>Connecting, or reading the Host's status and sessions.</summary>
    Connecting,

    /// <summary>Connected: the sessions shown are the Host's.</summary>
    Connected,

    /// <summary>No Host serves the pipe, and none was started.</summary>
    HostNotRunning,

    /// <summary>The connection could not be opened, or the Host refused it; the detail says why.</summary>
    Failed,

    /// <summary>The connection was open and has ended.</summary>
    Disconnected,

    /// <summary>
    /// The connection ended without being asked to (audit D16): the last list stays, dimmed, and the shell connects again with a
    /// growing wait until the Host answers.
    /// </summary>
    Reconnecting,
}
