using System.Text;
using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>
/// The client's messages (P7.4 contract 1; plan revision 104, design notes C3): one line each, members in a fixed
/// order, parameters held to the reader's own rules, and a server's request answered with <c>-32601</c> and its own id.
/// </summary>
public sealed class McpWriterTests
{
    [Fact]
    public void A_request_is_one_line_with_jsonrpc_id_method_and_params_in_that_order()
    {
        byte[] line = McpWriter.Request(McpId.Of(3), McpProtocol.ToolsList, "{\"cursor\":\"c2\"}"u8);

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\",\"params\":{\"cursor\":\"c2\"}}\n", Encoding.UTF8.GetString(line));
    }

    [Fact]
    public void A_notification_has_no_id_and_empty_parameters_are_left_out()
    {
        byte[] line = McpWriter.Notification(McpProtocol.Initialized, []);

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n", Encoding.UTF8.GetString(line));
    }

    [Fact]
    public void What_is_written_reads_back_as_what_was_meant()
    {
        byte[] line = McpWriter.Request(McpId.Of("r-1"), McpProtocol.ToolsCall, "{\"name\":\"t\",\"arguments\":{\"x\":[1,2]}}"u8);

        McpRequest request = Assert.IsType<McpRequest>(McpMessage.Parse(line.AsMemory(0, line.Length - 1)));
        Assert.Equal((McpId.Of("r-1"), "tools/call", 2), (request.Id, request.Method, request.Params!.Value.GetProperty("arguments").GetProperty("x").GetArrayLength()));
    }

    [Theory]
    [InlineData(7L, "{\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32601,\"message\":\"Method not found\"}}\n")]
    [InlineData(-1L, "{\"jsonrpc\":\"2.0\",\"id\":-1,\"error\":{\"code\":-32601,\"message\":\"Method not found\"}}\n")]
    public void A_servers_request_is_answered_with_method_not_found_and_its_own_id(long id, string expected) =>
        Assert.Equal(expected, Encoding.UTF8.GetString(McpWriter.MethodNotFound(McpId.Of(id))));

    [Fact]
    public void A_string_id_is_answered_as_the_same_string()
    {
        byte[] answer = McpWriter.MethodNotFound(McpId.Of("s\"1"));

        McpResponse response = Assert.IsType<McpResponse>(McpMessage.Parse(answer.AsMemory(0, answer.Length - 1)));
        Assert.Equal((McpId.Of("s\"1"), (long)McpProtocol.MethodNotFound), (response.Id, response.Error!.Code));
    }

    [Theory]
    [InlineData("[1]", "AG1-MCP-006")]
    [InlineData("{\"a\":1,\"a\":2}", "AG1-MCP-005")]
    [InlineData("{\"a\":", "AG1-MCP-007")]
    [InlineData("\"x\"", "AG1-MCP-007")]
    public void Parameters_break_the_same_rules_as_a_servers_message(string parameters, string code)
    {
        McpException refused = Assert.Throws<McpException>(() => McpWriter.Request(McpId.Of(1), "m", Encoding.UTF8.GetBytes(parameters)));

        Assert.Equal(code, refused.Code.Value);
    }

    [Fact]
    public void A_message_to_send_past_one_mebibyte_is_refused()
    {
        McpException refused = Assert.Throws<McpException>(() => McpWriter.Request(McpId.Of(1), "m", McpJson.OfSize(McpLimits.MaxMessageBytes - 10)));

        Assert.Equal(ErrorCodes.McpMessageTooLarge, refused.Code);
    }

    [Fact]
    public void A_method_must_be_named() =>
        Assert.Throws<ArgumentException>(() => McpWriter.Notification(string.Empty, []));
}
