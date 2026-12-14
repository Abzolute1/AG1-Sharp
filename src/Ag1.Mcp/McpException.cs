using Ag1.Domain.Errors;

namespace Ag1.Mcp;

/// <summary>
/// An MCP server broke contract 1 of P7.4, or a bound of it was hit (plan revision 104, design notes C3). The
/// operation fails; the connection is not reopened and nothing is sent again.
/// </summary>
public sealed class McpException : Ag1Exception
{
    /// <summary>Creates a malformed-message error.</summary>
    public McpException()
        : base(ErrorCodes.McpMalformed, "The MCP server sent a malformed message.")
    {
    }

    /// <summary>Creates a malformed-message error.</summary>
    public McpException(string message)
        : base(ErrorCodes.McpMalformed, message)
    {
    }

    /// <summary>Creates a malformed-message error with a cause.</summary>
    public McpException(string message, Exception innerException)
        : base(ErrorCodes.McpMalformed, message, innerException)
    {
    }

    /// <summary>Creates an error with one of the MCP codes.</summary>
    public McpException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates an error with one of the MCP codes and a cause.</summary>
    public McpException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
