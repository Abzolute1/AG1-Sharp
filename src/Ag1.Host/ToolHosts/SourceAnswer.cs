using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.ToolHosts;

/// <summary>Decodes workspace source refusals without accepting unknown error codes.</summary>
internal static class SourceAnswer
{
    // The refusals a revision or a manifest gives, raised with their own codes (plan revision 39, V6).
    private static readonly ErrorCode[] SourceErrors =
    [
        ErrorCodes.SourceTooLargeToCertify, ErrorCodes.IgnoreFileInvalid, ErrorCodes.ToolArgumentsInvalid,
        ErrorCodes.PathNotFound, ErrorCodes.PathIoFailed, ErrorCodes.PathLimitExceeded,
    ];

    /// <summary>
    /// An answer, or the tool host's refusal raised with its own code when it is one a revision or a manifest gives
    /// (plan revision 39, V6); anything else is <c>ToolHostFailed</c>.
    /// </summary>
    internal static void RequireAnswer(Envelope response, string what)
    {
        if (response.Kind == EnvelopeKind.Response)
        {
            return;
        }

        if (response.Kind == EnvelopeKind.Error && IpcBody.Decode<ErrorBody>(response.Body) is { } error)
        {
            // ErrorCode is a value: an index says whether the code is one of these, a default would not.
            int known = Array.FindIndex(SourceErrors, code => string.Equals(code.Value, error.Code, StringComparison.Ordinal));
            throw known >= 0
                ? new ToolException(SourceErrors[known], error.Message)
                : new ToolException(ErrorCodes.ToolHostFailed, $"The tool host refused to report {what} ({error.Code}).");
        }

        throw new ToolException(ErrorCodes.ToolHostFailed, $"The tool host did not report {what}.");
    }
}
