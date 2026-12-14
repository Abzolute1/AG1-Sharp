namespace Ag1.Contracts.Ipc;

/// <summary>
/// A client started the Host and it did not come up (audit 2026-12-02, P4): its executable is missing, Windows would not start
/// it, it wrote why it stopped to <see cref="HostEnvironment.StartErrorFileName"/>, or it did not answer in time. The message
/// says which, in words the person can act on.
/// </summary>
public sealed class HostStartException : Exception
{
    /// <summary>Creates the exception with what went wrong.</summary>
    public HostStartException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with what went wrong and its cause.</summary>
    public HostStartException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with a general message.</summary>
    public HostStartException()
        : base("The Host did not start.")
    {
    }
}
