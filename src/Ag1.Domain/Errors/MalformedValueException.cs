namespace Ag1.Domain.Errors;

/// <summary>A value (identifier, digest, stream id, timestamp) does not have its required textual form.</summary>
public sealed class MalformedValueException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public MalformedValueException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public MalformedValueException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public MalformedValueException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public MalformedValueException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public MalformedValueException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
