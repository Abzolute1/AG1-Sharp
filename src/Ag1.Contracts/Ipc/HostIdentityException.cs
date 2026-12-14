namespace Ag1.Contracts.Ipc;

/// <summary>
/// The Host's pipe is served by something that is not this client's Host (audit 2026-12-02, P2): another Windows account owns
/// the pipe, or the process that serves it is not the <c>ag1s-host.exe</c> installed beside the client. The client has sent
/// nothing on it, and closed it.
/// </summary>
public sealed class HostIdentityException : Exception
{
    /// <summary>Creates the exception with what was found.</summary>
    public HostIdentityException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with what was found and what Windows said.</summary>
    public HostIdentityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with a general message.</summary>
    public HostIdentityException()
        : base("The Host's pipe is not served by this client's Host.")
    {
    }
}
