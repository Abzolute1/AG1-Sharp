namespace Ag1.Domain.Errors;

/// <summary>The journal refused an append, could not be opened, or failed verification.</summary>
public sealed class JournalException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public JournalException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public JournalException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public JournalException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public JournalException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public JournalException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
