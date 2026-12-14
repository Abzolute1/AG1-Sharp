using Ag1.Domain.Errors;

namespace Ag1.Domain.Canonical;

/// <summary>An input was rejected by AG1-CJ1 canonicalisation. The error code identifies the reason.</summary>
public sealed class CanonicalJsonException : Ag1Exception
{
    /// <summary>Creates a rejection for input that is not valid JSON.</summary>
    public CanonicalJsonException()
        : this(CanonicalJsonRejection.InvalidJson)
    {
    }

    /// <summary>Creates a rejection for input that is not valid JSON.</summary>
    public CanonicalJsonException(string message)
        : base(ErrorCodes.CanonicalInvalidJson, message)
    {
    }

    /// <summary>Creates a rejection for input that is not valid JSON.</summary>
    public CanonicalJsonException(string message, Exception innerException)
        : base(ErrorCodes.CanonicalInvalidJson, message, innerException)
    {
    }

    /// <summary>Creates a rejection with one of the canonical-JSON codes.</summary>
    public CanonicalJsonException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates a rejection with one of the canonical-JSON codes and a cause.</summary>
    public CanonicalJsonException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }

    /// <summary>Creates a rejection for a specific reason.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rejection"/> is not a rejection.</exception>
    public CanonicalJsonException(CanonicalJsonRejection rejection)
        : base(CodeFor(rejection), Describe(rejection))
    {
    }

    /// <summary>Why the input was rejected, derived from the error code.</summary>
    public CanonicalJsonRejection Rejection
    {
        get
        {
            foreach ((CanonicalJsonRejection rejection, ErrorCode code, _) in Reasons)
            {
                if (code == Code)
                {
                    return rejection;
                }
            }

            return CanonicalJsonRejection.InvalidJson;
        }
    }

    private static (CanonicalJsonRejection Rejection, ErrorCode Code, string Description)[] Reasons =>
    [
        (CanonicalJsonRejection.TooLarge, ErrorCodes.CanonicalTooLarge, "The JSON input is larger than 1 MiB."),
        (CanonicalJsonRejection.ByteOrderMark, ErrorCodes.CanonicalByteOrderMark, "The JSON input starts with a byte-order mark."),
        (CanonicalJsonRejection.InvalidUtf8, ErrorCodes.CanonicalInvalidUtf8, "The JSON input is not well-formed UTF-8."),
        (CanonicalJsonRejection.InvalidJson, ErrorCodes.CanonicalInvalidJson, "The input is not a single RFC 8259 JSON value."),
        (CanonicalJsonRejection.TooDeep, ErrorCodes.CanonicalTooDeep, "The JSON input nests arrays and objects more than 64 deep."),
        (CanonicalJsonRejection.DuplicateMember, ErrorCodes.CanonicalDuplicateMember, "A JSON object has two members with the same name."),
        (CanonicalJsonRejection.UnpairedSurrogate, ErrorCodes.CanonicalUnpairedSurrogate, "A JSON string contains an unpaired UTF-16 surrogate."),
    ];

    private static ErrorCode CodeFor(CanonicalJsonRejection rejection) => Find(rejection).Code;

    private static string Describe(CanonicalJsonRejection rejection) => Find(rejection).Description;

    private static (CanonicalJsonRejection Rejection, ErrorCode Code, string Description) Find(CanonicalJsonRejection rejection)
    {
        foreach ((CanonicalJsonRejection Rejection, ErrorCode Code, string Description) reason in Reasons)
        {
            if (reason.Rejection == rejection)
            {
                return reason;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(rejection), rejection, "Not a rejection reason.");
    }
}
