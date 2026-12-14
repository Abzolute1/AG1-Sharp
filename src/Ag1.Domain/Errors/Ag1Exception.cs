namespace Ag1.Domain.Errors;

/// <summary>
/// Base of every error AG1 Sharp raises on purpose. Carries a stable <see cref="ErrorCode"/> whose class
/// decides how the error is handled (design spec §7.2). Expected outcomes such as "denied" are values, not exceptions.
/// </summary>
public class Ag1Exception : Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public Ag1Exception()
        : this(ErrorCodes.Unspecified, "An unspecified AG1 error occurred.")
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public Ag1Exception(string message)
        : this(ErrorCodes.Unspecified, message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public Ag1Exception(string message, Exception innerException)
        : this(ErrorCodes.Unspecified, message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public Ag1Exception(ErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public Ag1Exception(ErrorCode code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>The stable identifier of this error.</summary>
    public ErrorCode Code { get; }

    /// <summary>The handling class, taken from <see cref="Code"/>.</summary>
    public ErrorClass Class => Code.Class;
}
