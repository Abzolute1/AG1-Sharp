using Ag1.Domain.Containment;

namespace Ag1.Domain.Errors;

/// <summary>A directory was refused as a workspace or toolchain grant. Nothing on disk was changed.</summary>
public sealed class GrantRefusedException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public GrantRefusedException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public GrantRefusedException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public GrantRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public GrantRefusedException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public GrantRefusedException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }

    /// <summary>Creates a refusal for <paramref name="reason"/>.</summary>
    public GrantRefusedException(GrantRefusal reason, string message)
        : base(ErrorCodes.GrantRefused, message)
    {
        Reason = reason;
    }

    /// <summary>Why the directory was refused.</summary>
    public GrantRefusal Reason { get; }
}
