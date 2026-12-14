namespace Ag1.Domain.Errors;

/// <summary>
/// A containment boundary could not be established or verified, or a launch request was refused. A launch that
/// raises this has failed closed: no contained process is running.
/// </summary>
public sealed class ContainmentException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public ContainmentException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public ContainmentException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public ContainmentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public ContainmentException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public ContainmentException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
