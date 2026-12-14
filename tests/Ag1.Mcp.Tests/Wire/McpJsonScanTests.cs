using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>
/// AC-7.01's limits of one message (P7.4 contract 1; plan revision 104, design notes C3): each at its edge and one
/// past it, each refusal with its own code, and the order in which they are judged.
/// </summary>
public sealed class McpJsonScanTests
{
    [Fact]
    public void A_message_of_exactly_one_mebibyte_is_taken_and_one_byte_more_is_too_large()
    {
        McpJsonScan.Check(McpJson.OfSize(McpLimits.MaxMessageBytes));

        Refused(McpJson.OfSize(McpLimits.MaxMessageBytes + 1), ErrorCodes.McpMessageTooLarge);
    }

    [Fact]
    public void Thirty_two_levels_are_taken_and_thirty_three_are_too_deep()
    {
        McpJsonScan.Check(McpJson.Nested(McpLimits.MaxDepth));

        Refused(McpJson.Nested(McpLimits.MaxDepth + 1), ErrorCodes.McpTooDeep);
    }

    [Fact]
    public void Arrays_count_as_levels_too()
    {
        byte[] deep = McpJson.Bytes("{\"a\":" + new string('[', McpLimits.MaxDepth) + new string(']', McpLimits.MaxDepth) + "}");

        Refused(deep, ErrorCodes.McpTooDeep);
    }

    [Fact]
    public void Twenty_thousand_values_are_taken_and_one_more_is_too_many()
    {
        McpJsonScan.Check(McpJson.Values(McpLimits.MaxNodes));

        Refused(McpJson.Values(McpLimits.MaxNodes + 1), ErrorCodes.McpTooManyNodes);
    }

    [Fact]
    public void Member_names_are_not_values_but_every_value_kind_is()
    {
        // The root, then a string, a number, true, false, null, an empty object and an empty array: 8 values, 7 names.
        byte[] all = McpJson.Bytes("{\"s\":\"x\",\"n\":1,\"t\":true,\"f\":false,\"z\":null,\"o\":{},\"a\":[]}");
        McpJsonScan.Check(all);

        byte[] padded = McpJson.Bytes("{\"s\":\"x\",\"n\":1,\"t\":true,\"f\":false,\"z\":null,\"o\":{},\"a\":[" + string.Join(',', Enumerable.Repeat("1", McpLimits.MaxNodes - 8)) + "]}");
        McpJsonScan.Check(padded);
        byte[] over = McpJson.Bytes("{\"s\":\"x\",\"n\":1,\"t\":true,\"f\":false,\"z\":null,\"o\":{},\"a\":[" + string.Join(',', Enumerable.Repeat("null", McpLimits.MaxNodes - 7)) + "]}");
        Refused(over, ErrorCodes.McpTooManyNodes);
    }

    [Theory]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"a\":1,\"\\u0061\":2}")]
    [InlineData("{\"o\":{\"b\":true,\"b\":false}}")]
    public void A_name_repeated_within_one_object_is_refused_even_when_spelled_with_escapes(string json) =>
        Refused(McpJson.Bytes(json), ErrorCodes.McpDuplicateKey);

    [Fact]
    public void The_same_name_in_two_objects_is_not_a_repetition() =>
        McpJsonScan.Check(McpJson.Bytes("{\"a\":{\"a\":1},\"b\":[{\"a\":1},{\"a\":2}]}"));

    [Theory]
    [InlineData("[{\"jsonrpc\":\"2.0\",\"method\":\"ping\",\"id\":1}]")]
    [InlineData("[]")]
    public void A_batch_is_refused(string json) => Refused(McpJson.Bytes(json), ErrorCodes.McpBatchRejected);

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{\"a\":1} {\"b\":2}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("{\"a\":1 // note\n}")]
    [InlineData("{a:1}")]
    [InlineData("{\"a\":01}")]
    public void What_is_not_one_JSON_object_is_malformed(string json) => Refused(McpJson.Bytes(json), ErrorCodes.McpMalformed);

    [Fact]
    public void Bytes_that_are_not_UTF_8_are_malformed()
    {
        byte[] invalid = [.. McpJson.Bytes("{\"a\":\""), 0xC3, 0x28, .. McpJson.Bytes("\"}")];

        Refused(invalid, ErrorCodes.McpMalformed);
    }

    [Fact]
    public void A_byte_order_mark_is_malformed() =>
        Refused([0xEF, 0xBB, 0xBF, .. McpJson.Bytes("{}")], ErrorCodes.McpMalformed);

    [Fact]
    public void The_rules_are_judged_in_their_order_whatever_the_message_breaks_first()
    {
        // Too deep, with a repeated name before the depth is reached: the depth decides.
        byte[] deepAndRepeated = McpJson.Bytes("{\"r\":1,\"r\":2,\"a\":" + string.Concat(Enumerable.Repeat("{\"a\":", McpLimits.MaxDepth)) + "{}" + new string('}', McpLimits.MaxDepth) + "}");
        Refused(deepAndRepeated, ErrorCodes.McpTooDeep);

        // A batch that is also too deep: the batch decides.
        byte[] deepBatch = McpJson.Bytes(new string('[', McpLimits.MaxDepth + 1) + new string(']', McpLimits.MaxDepth + 1));
        Refused(deepBatch, ErrorCodes.McpBatchRejected);

        // Too many values, and a repeated name: the values decide.
        byte[] manyAndRepeated = McpJson.Bytes("{\"r\":1,\"r\":2,\"a\":[" + string.Join(',', Enumerable.Repeat("1", McpLimits.MaxNodes)) + "]}");
        Refused(manyAndRepeated, ErrorCodes.McpTooManyNodes);

        // Too large and not UTF-8: the size decides, before anything is read.
        byte[] largeAndInvalid = [.. McpJson.OfSize(McpLimits.MaxMessageBytes + 1)];
        largeAndInvalid[10] = 0xFF;
        Refused(largeAndInvalid, ErrorCodes.McpMessageTooLarge);
    }

    [Fact]
    public void Every_code_has_the_class_the_batch_gives_it()
    {
        Assert.Equal(
            [ErrorClass.Capacity, ErrorClass.Capacity, ErrorClass.External, ErrorClass.External, ErrorClass.External, ErrorClass.External, ErrorClass.External, ErrorClass.External, ErrorClass.Capacity],
            [ErrorCodes.McpMessageTooLarge.Class, ErrorCodes.McpOperationTooLarge.Class, ErrorCodes.McpTooDeep.Class, ErrorCodes.McpTooManyNodes.Class, ErrorCodes.McpDuplicateKey.Class,
                ErrorCodes.McpBatchRejected.Class, ErrorCodes.McpMalformed.Class, ErrorCodes.McpRevisionMismatch.Class, ErrorCodes.McpCatalogTooLarge.Class]);
    }

    private static void Refused(byte[] json, ErrorCode code)
    {
        McpException refused = Assert.Throws<McpException>(() => McpJsonScan.Check(json));
        Assert.Equal(code, refused.Code);
    }
}
