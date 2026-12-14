namespace Ag1.Domain.Errors;

/// <summary>The content-addressed blob store refused a write or failed a verified read.</summary>
public sealed class BlobException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public BlobException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public BlobException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public BlobException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public BlobException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public BlobException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
