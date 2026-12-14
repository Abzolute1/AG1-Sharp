using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>
/// AC-7.01's reading of one message (P7.4 contract 1; plan revision 104, design notes C3): a request, a
/// notification and a response told apart; <c>jsonrpc</c>, the id, the error and the parameters held to their shapes.
/// </summary>
public sealed class McpMessageTests
{
    [Fact]
    public void A_request_has_a_method_and_an_id()
    {
        McpRequest request = Assert.IsType<McpRequest>(Parse("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"sampling/createMessage\",\"params\":{\"x\":1}}"));

        Assert.Equal((McpId.Of(7), "sampling/createMessage"), (request.Id, request.Method));
        Assert.Equal(1, request.Params!.Value.GetProperty("x").GetInt32());
    }

    [Fact]
    public void A_notification_has_a_method_and_no_id()
    {
        McpNotification notification = Assert.IsType<McpNotification>(Parse("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\"}"));

        Assert.Equal(("notifications/cancelled", (JsonElement?)null), (notification.Method, notification.Params));
    }

    [Fact]
    public void A_response_has_an_id_and_exactly_one_of_a_result_and_an_error()
    {
        McpResponse result = Assert.IsType<McpResponse>(Parse("{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"result\":{\"tools\":[]}}"));
        McpResponse error = Assert.IsType<McpResponse>(Parse("{\"jsonrpc\":\"2.0\",\"id\":2,\"error\":{\"code\":-32602,\"message\":\"bad\",\"data\":[1]}}"));

        Assert.Equal((McpId.Of("a"), (McpError?)null), (result.Id, result.Error));
        Assert.Equal(JsonValueKind.Array, result.Result!.Value.GetProperty("tools").ValueKind);
        Assert.Equal((McpId.Of(2), (JsonElement?)null, -32602L, "bad"), (error.Id, error.Result, error.Error!.Code, error.Error.Message));
        Assert.Equal(1, error.Error.Data!.Value[0].GetInt32());
    }

    [Fact]
    public void A_null_result_is_still_a_result() =>
        Assert.Equal(JsonValueKind.Null, Assert.IsType<McpResponse>(Parse("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":null}")).Result!.Value.ValueKind);

    [Fact]
    public void What_a_message_holds_outlives_its_bytes()
    {
        byte[] bytes = McpJson.Bytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"k\":\"v\"}}");
        McpResponse response = Assert.IsType<McpResponse>(McpMessage.Parse(bytes));
        Array.Clear(bytes);

        Assert.Equal("v", response.Result!.Value.GetProperty("k").GetString());
    }

    [Theory]
    [InlineData("{\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"1.0\",\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.1\",\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":2.0,\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"result\":{}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{},\"error\":{\"code\":1,\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":\"bad\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":1.5,\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":1}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"message\":\"m\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":1,\"message\":2}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":7}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":\"x\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":null}")]
    public void A_message_of_no_shape_is_malformed(string json) => Refused(json, ErrorCodes.McpMalformed);

    [Theory]
    [InlineData("null")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("9223372036854775808")]
    public void An_id_that_is_neither_a_string_nor_a_64_bit_integer_is_malformed(string id) =>
        Refused("{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{}}", ErrorCodes.McpMalformed);

    [Fact]
    public void The_largest_and_smallest_64_bit_ids_are_taken()
    {
        Assert.Equal(McpId.Of(long.MaxValue), Assert.IsType<McpResponse>(Parse("{\"jsonrpc\":\"2.0\",\"id\":9223372036854775807,\"result\":{}}")).Id);
        Assert.Equal(McpId.Of(long.MinValue), Assert.IsType<McpResponse>(Parse("{\"jsonrpc\":\"2.0\",\"id\":-9223372036854775808,\"result\":{}}")).Id);
    }

    [Fact]
    public void A_string_id_and_a_number_id_with_the_same_digits_are_different_ids()
    {
        Assert.NotEqual(McpId.Of("1"), McpId.Of(1));
        Assert.Equal(("\"1\"", "1"), (McpId.Of("1").ToString(), McpId.Of(1).ToString()));
    }

    [Fact]
    public void The_scan_comes_first() => Refused("[{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}]", ErrorCodes.McpBatchRejected);

    private static McpMessage Parse(string json) => McpMessage.Parse(McpJson.Bytes(json));

    private static void Refused(string json, ErrorCode code)
    {
        McpException refused = Assert.Throws<McpException>(() => Parse(json));
        Assert.Equal(code, refused.Code);
    }
}
