using Ag1.Domain.Errors;

namespace Ag1.Mcp.Tests;

/// <summary>An MCP error without a code of its own is a malformed message (plan revision 104, design notes C3).</summary>
public sealed class McpExceptionTests
{
    [Fact]
    public void The_standard_constructors_give_the_malformed_code()
    {
        var cause = new InvalidOperationException("cause");

        Assert.Equal(ErrorCodes.McpMalformed, new McpException().Code);
        Assert.Equal((ErrorCodes.McpMalformed, "m"), (new McpException("m").Code, new McpException("m").Message));
        Assert.Same(cause, new McpException("m", cause).InnerException);
        Assert.Equal(ErrorCodes.McpMalformed, new McpException("m", cause).Code);
    }
}
