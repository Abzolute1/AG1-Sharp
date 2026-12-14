using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What <see cref="ShellLink"/> tells the shell about its connection, each on the connection's own thread.</summary>
internal interface IShellLinkOwner
{
    /// <summary>Whether the shell still waits to connect again, so that another attempt is worth making.</summary>
    bool IsReconnecting { get; }

    /// <summary>An event the Host pushed.</summary>
    ValueTask OnEventAsync(Envelope envelope);

    /// <summary>The Host refused a request with <paramref name="code"/>.</summary>
    void Refused(string code);

    /// <summary>A connection was opened and read; <paramref name="keep"/> when it was opened again after the Host went away.</summary>
    void Opened(ShellOpening opening, bool keep);

    /// <summary>An attempt to connect failed; <paramref name="keep"/> when the shell reconnects and keeps what it shows.</summary>
    void Failed(bool keep, ConnectionState state, string? detail);

    /// <summary>The connection ended without being asked to; the link connects again.</summary>
    void Lost();

    /// <summary>The Host listed the sessions again.</summary>
    void Listed(IReadOnlyList<SessionItem> sessions);
}
