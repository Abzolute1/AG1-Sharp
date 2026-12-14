using Ag1.Domain.Errors;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// A peer broke the framing or envelope rules (design spec §7.5). The connection must be closed; there is no
/// way to resynchronise a byte stream after a bad frame.
/// </summary>
public sealed class FrameProtocolException : Ag1Exception
{
    /// <summary>Creates a framing violation.</summary>
    public FrameProtocolException()
        : base(ErrorCodes.FrameMalformed, "The peer sent a malformed frame.")
    {
    }

    /// <summary>Creates a framing violation.</summary>
    public FrameProtocolException(string message)
        : base(ErrorCodes.FrameMalformed, message)
    {
    }

    /// <summary>Creates a framing violation with a cause.</summary>
    public FrameProtocolException(string message, Exception innerException)
        : base(ErrorCodes.FrameMalformed, message, innerException)
    {
    }

    /// <summary>Creates a violation with one of the IPC codes.</summary>
    public FrameProtocolException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates a violation with one of the IPC codes and a cause.</summary>
    public FrameProtocolException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
