using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Tests.Support;

/// <summary>Reading what a request tells the model.</summary>
internal static class RequestText
{
    /// <summary>The request-local tail: the last message of a request.</summary>
    public static string Tail(this ModelRequest request) => ((TailMessage)request.Messages[^1]).Text;

    /// <summary>Every tool result of a request, in order.</summary>
    public static IReadOnlyList<ToolResultMessage> ToolResults(this ModelRequest request) => [.. request.Messages.OfType<ToolResultMessage>()];

    /// <summary>The line the harness writes for a call that ended with <paramref name="code"/>.</summary>
    public static string ErrorLine(ErrorCode code, string message) => $"error: {code.Class} ({code.Value}): {message}";
}
