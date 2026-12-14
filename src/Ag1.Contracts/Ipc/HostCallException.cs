namespace Ag1.Contracts.Ipc;

/// <summary>The Host answered a request with an error, or the connection to it ended before it answered.</summary>
public sealed class HostCallException : Exception
{
    /// <summary>Creates the exception without a code.</summary>
    public HostCallException()
    {
    }

    /// <summary>Creates the exception without a code.</summary>
    public HostCallException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception without a code.</summary>
    public HostCallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for an error the Host reported.</summary>
    public HostCallException(string code, string message)
        : base(message) => Code = code;

    /// <summary>The Host's error code, <c>AG1-&lt;AREA&gt;-&lt;nnn&gt;</c>; empty when the connection ended instead.</summary>
    public string Code { get; } = string.Empty;
}
