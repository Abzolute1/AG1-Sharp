using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// <c>turn.model_responded</c>'s optional member <c>cachedInputTokens</c> (P5.4 contract 13; plan revision 65,
/// design notes C5, ADR-14): written when set, in its sorted place; an event written without
/// it decodes as it did, with none.
/// </summary>
public sealed class CachedInputPayloadTests
{
    private const string Trn = "trn_00000000000000000000000000000005";
    private const string Digest2 = "sha256:d4735e3a265e16eee03f59718b9b5d03019c07d8b6c51f90da3a666eec13ab35";

    private static readonly TurnId Turn = new(5);
    private static readonly Sha256Digest D2 = Sha256Digest.Compute("2"u8);

    [Fact]
    public void The_cached_input_is_written_when_it_is_set()
    {
        var responded = new TurnModelResponded(Turn, 1, D2, 512, 120, 14, StopReason.ToolUse, 80);
        string json = "{\"cachedInputTokens\":80,\"inputTokens\":120,\"outputTokens\":14,\"request\":1,\"response\":\"" + Digest2 + "\",\"responseBytes\":512,\"stop\":\"ToolUse\",\"turnId\":\"" + Trn + "\"}";

        Assert.Equal(json, Encoding.UTF8.GetString(EventRegistry.Encode(responded)));
        Assert.Equal(responded, EventRegistry.Decode(EventTypes.TurnModelResponded, 1, Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void An_answer_written_before_the_member_decodes_with_none()
    {
        string json = "{\"inputTokens\":120,\"outputTokens\":14,\"request\":1,\"response\":\"" + Digest2 + "\",\"responseBytes\":512,\"stop\":\"ToolUse\",\"turnId\":\"" + Trn + "\"}";

        var decoded = (TurnModelResponded)EventRegistry.Decode(EventTypes.TurnModelResponded, 1, Encoding.UTF8.GetBytes(json));

        Assert.Equal(new TurnModelResponded(Turn, 1, D2, 512, 120, 14, StopReason.ToolUse), decoded);
        Assert.Null(decoded.CachedInputTokens);
        Assert.Equal(json, Encoding.UTF8.GetString(EventRegistry.Encode(decoded)));
    }
}
