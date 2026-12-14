using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>AC-7.01's bounds of one operation (P7.4 contract 1; plan revision 104, design notes C3): 128 messages and 8 MiB.</summary>
public sealed class McpOperationMeterTests
{
    [Fact]
    public void One_hundred_and_twenty_eight_messages_are_taken_and_the_next_is_refused()
    {
        var meter = new McpOperationMeter();
        for (int message = 0; message < McpLimits.MaxOperationMessages; message++)
        {
            meter.Count(1);
        }

        McpException refused = Assert.Throws<McpException>(() => meter.Count(1));
        Assert.Equal((ErrorCodes.McpOperationTooLarge, 128, 128L), (refused.Code, meter.Messages, meter.Bytes));
    }

    [Fact]
    public void Eight_mebibytes_are_taken_and_one_byte_more_is_refused()
    {
        var meter = new McpOperationMeter();
        for (int message = 0; message < 8; message++)
        {
            meter.Count(McpLimits.MaxMessageBytes);
        }

        Assert.Equal(McpLimits.MaxOperationBytes, meter.Bytes);
        McpException refused = Assert.Throws<McpException>(() => meter.Count(1));
        Assert.Equal(ErrorCodes.McpOperationTooLarge, refused.Code);
    }

    [Fact]
    public void A_refused_message_is_not_counted()
    {
        var meter = new McpOperationMeter();
        meter.Count(McpLimits.MaxMessageBytes);
        for (int message = 0; message < 7; message++)
        {
            meter.Count(McpLimits.MaxMessageBytes);
        }

        _ = Assert.Throws<McpException>(() => meter.Count(2));
        Assert.Equal((8, McpLimits.MaxOperationBytes), (meter.Messages, meter.Bytes));
    }

    [Fact]
    public void A_negative_size_is_a_caller_error() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpOperationMeter().Count(-1));
}
