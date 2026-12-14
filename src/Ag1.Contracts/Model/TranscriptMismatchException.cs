using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Model;

/// <summary>
/// In strict mode a request did not have the digest its transcript expects. Carries the canonical description
/// of the request that was made, which is what a comparison with an earlier run needs.
/// </summary>
public sealed class TranscriptMismatchException : Ag1Exception
{
    /// <summary>Creates the exception without the details of a request.</summary>
    public TranscriptMismatchException()
        : this("A model request does not have the digest its transcript expects.")
    {
    }

    /// <summary>Creates the exception without the details of a request.</summary>
    public TranscriptMismatchException(string message)
        : base(ErrorCodes.TranscriptMismatch, message)
    {
        ActualDescription = string.Empty;
    }

    /// <summary>Creates the exception without the details of a request.</summary>
    public TranscriptMismatchException(string message, Exception innerException)
        : base(ErrorCodes.TranscriptMismatch, message, innerException)
    {
        ActualDescription = string.Empty;
    }

    /// <summary>Creates the exception with <paramref name="code"/> and without the details of a request.</summary>
    public TranscriptMismatchException(ErrorCode code, string message)
        : base(code, message)
    {
        ActualDescription = string.Empty;
    }

    /// <summary>Creates the exception with <paramref name="code"/> and without the details of a request.</summary>
    public TranscriptMismatchException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
        ActualDescription = string.Empty;
    }

    /// <summary>Creates the exception for request number <paramref name="request"/>, counted from 1.</summary>
    public TranscriptMismatchException(int request, Sha256Digest expected, Sha256Digest actual, string actualDescription)
        : base(ErrorCodes.TranscriptMismatch, $"Model request {request} has digest {actual} but the transcript expects {expected}.\n{actualDescription}")
    {
        Request = request;
        Expected = expected;
        Actual = actual;
        ActualDescription = actualDescription;
    }

    /// <summary>The number of the request, counted from 1.</summary>
    public int Request { get; }

    /// <summary>The digest the transcript expects.</summary>
    public Sha256Digest Expected { get; }

    /// <summary>The digest of the request that was made.</summary>
    public Sha256Digest Actual { get; }

    /// <summary>The canonical description of the request that was made.</summary>
    public string ActualDescription { get; }
}
