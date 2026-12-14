namespace Ag1.Domain.Errors;

/// <summary>A tool call could not be prepared, run or accounted for (design spec §7.5, P3.4 contract 8).</summary>
public sealed class ToolException : Ag1Exception
{
    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ToolHostFailed"/>.</summary>
    public ToolException()
        : base(ErrorCodes.ToolHostFailed, "A tool could not be run.")
    {
    }

    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ToolHostFailed"/>.</summary>
    public ToolException(string message)
        : base(ErrorCodes.ToolHostFailed, message)
    {
    }

    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ToolHostFailed"/>.</summary>
    public ToolException(string message, Exception innerException)
        : base(ErrorCodes.ToolHostFailed, message, innerException)
    {
    }

    /// <summary>Creates the exception with <paramref name="code"/>.</summary>
    public ToolException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates the exception with <paramref name="code"/>.</summary>
    public ToolException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
