using Ag1.Domain.Containment;

namespace Ag1.Domain.Errors;

/// <summary>A path inside a workspace was refused, or an operation on it failed.</summary>
public sealed class WorkspacePathException : Ag1Exception
{
    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public WorkspacePathException()
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public WorkspacePathException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an unclassified error, which is treated as a bug.</summary>
    public WorkspacePathException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an error with a catalogued code.</summary>
    public WorkspacePathException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with a catalogued code and a cause.</summary>
    public WorkspacePathException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }

    /// <summary>Creates a refusal for <paramref name="refusal"/>; the code follows from the reason.</summary>
    public WorkspacePathException(PathRefusal refusal, string message)
        : base(CodeFor(refusal), message)
    {
        Refusal = refusal;
    }

    /// <summary>Why the path was refused; <see cref="PathRefusal.None"/> when the error is not a refusal.</summary>
    public PathRefusal Refusal { get; }

    private static ErrorCode CodeFor(PathRefusal refusal) => refusal switch
    {
        PathRefusal.ReparsePoint => ErrorCodes.PathRefusedReparsePoint,
        PathRefusal.Alias => ErrorCodes.PathRefusedAlias,
        PathRefusal.OutsideRoot => ErrorCodes.PathOutsideRoot,
        _ => ErrorCodes.PathRefused,
    };
}
