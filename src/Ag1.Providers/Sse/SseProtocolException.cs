using Ag1.Domain.Errors;

namespace Ag1.Providers.Sse;

/// <summary>An event stream broke the decoder's bounds (P5.4 contract 4): an event or a line of more than 2 MiB. Code <c>AG1-PRV-009</c>.</summary>
public sealed class SseProtocolException : Ag1Exception
{
    /// <summary>Creates the exception.</summary>
    public SseProtocolException()
        : base(ErrorCodes.SseProtocol, "The event stream broke the decoder's bounds.")
    {
    }

    /// <summary>Creates the exception.</summary>
    public SseProtocolException(string message)
        : base(ErrorCodes.SseProtocol, message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public SseProtocolException(string message, Exception innerException)
        : base(ErrorCodes.SseProtocol, message, innerException)
    {
    }

    /// <summary>Creates the exception with another code, as every exception of the harness may carry one.</summary>
    public SseProtocolException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates the exception with another code and a cause.</summary>
    public SseProtocolException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
