namespace Ag1.Domain.Errors;

/// <summary>A single-use authority object (ticket or approval grant) could not be used.</summary>
public sealed class AuthorityException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public AuthorityException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public AuthorityException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public AuthorityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public AuthorityException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public AuthorityException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
