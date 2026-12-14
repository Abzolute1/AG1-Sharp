using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Tests.Tools;

/// <summary>design spec §7.5: a receipt has one byte form, AG1-CJ1, and its digest is the result digest.</summary>
public sealed class ToolReceiptCodecTests
{
    private static readonly Sha256Digest Before = Sha256Digest.Compute("before"u8);
    private static readonly Sha256Digest After = Sha256Digest.Compute("after"u8);

    private static ToolReceipt Written() => new(
        "write",
        EffectCertainty.Committed,
        Error: null,
        new TargetChange("docs/readme.md", Before, After),
        [new StreamSummary(ToolStreams.Before, 6, Before), new StreamSummary(ToolStreams.Diff, 120, After)],
        Json("""{"bytes":5}"""));

    [Fact]
    public void A_receipt_is_written_in_canonical_form_with_every_member()
    {
        byte[] bytes = ToolReceiptCodec.Encode(Written());

        Assert.True(CanonicalJson.IsCanonical(bytes));
        Assert.Equal(
            "{\"data\":{\"bytes\":5},\"effect\":\"Committed\",\"error\":null,\"streams\":[{\"bytes\":6,\"name\":\"before\",\"sha256\":\"" + Before
            + "\"},{\"bytes\":120,\"name\":\"diff\",\"sha256\":\"" + After + "\"}],\"target\":{\"after\":\"" + After + "\",\"before\":\"" + Before
            + "\",\"path\":\"docs/readme.md\"},\"tool\":\"write\"}",
            Encoding.UTF8.GetString(bytes));
        Assert.Equal(Sha256Digest.Compute(bytes), ToolReceiptCodec.Digest(bytes));
    }

    [Fact]
    public void A_receipt_round_trips_and_names_its_streams()
    {
        ToolReceipt failed = new("edit", EffectCertainty.None, new ToolFailure("AG1-PTH-008", ErrorClass.Conflict, "The file changed."), new TargetChange("a.txt", null, null), [], Json("{}"));

        ToolReceipt written = ToolReceiptCodec.Decode(ToolReceiptCodec.Encode(Written()));
        ToolReceipt refused = ToolReceiptCodec.Decode(ToolReceiptCodec.Encode(failed));

        Assert.Equal(("write", EffectCertainty.Committed, new TargetChange("docs/readme.md", Before, After)), (written.Tool, written.Effect, written.Target));
        Assert.Equal(new StreamSummary(ToolStreams.Diff, 120, After), written.FindStream(ToolStreams.Diff));
        Assert.Null(written.FindStream(ToolStreams.Output));
        Assert.Equal(5, written.Data.GetProperty("bytes").GetInt32());
        Assert.Equal(failed.Error, refused.Error);
        Assert.Equal(new TargetChange("a.txt", null, null), refused.Target);
    }

    [Fact]
    public void A_failure_is_taken_from_the_error_it_describes()
    {
        var error = new JournalException(ErrorCodes.JournalLocked, "The journal is in use.");

        Assert.Equal(new ToolFailure("AG1-JRN-001", ErrorClass.Conflict, "The journal is in use."), ToolFailure.From(error));
    }

    [Fact]
    public void A_receipt_that_is_not_well_formed_is_not_written()
    {
        ToolReceipt good = Written();

        Assert.Equal(ErrorCodes.ToolReceiptInvalid, Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Tool = string.Empty })).Code);
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Effect = EffectCertainty.Unknown }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Data = Json("[]") }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Error = new ToolFailure(string.Empty, ErrorClass.Bug, "x") }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Streams = [new StreamSummary(string.Empty, 1, Before)] }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Streams = [new StreamSummary("diff", -1, Before)] }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Streams = [new StreamSummary("diff", 1, Before), new StreamSummary("diff", 2, After)] }));
        Assert.Throws<ToolException>(() => ToolReceiptCodec.Encode(good with { Data = Json("{\"text\":\"" + new string('x', CanonicalJson.MaxInputBytes) + "\"}") }));
    }

    [Theory]
    [InlineData("""{"data":{},"effect":"None","error":null,"streams":[],"target":null,"tool":"ls","extra":1}""")]
    [InlineData("""{"data":{},"effect":"None","error":null,"streams":[],"target":null}""")]
    [InlineData("""{"data":{},"effect":"none","error":null,"streams":[],"target":null,"tool":"ls"}""")]
    [InlineData("""{"data":{},"effect":"Unknown","error":null,"streams":[],"target":null,"tool":"ls"}""")]
    [InlineData("""{"data":[],"effect":"None","error":null,"streams":[],"target":null,"tool":"ls"}""")]
    [InlineData("""{ "data":{},"effect":"None","error":null,"streams":[],"target":null,"tool":"ls"}""")]
    [InlineData("""{"tool":"ls","data":{},"effect":"None","error":null,"streams":[],"target":null}""")]
    [InlineData("""null""")]
    [InlineData("""[]""")]
    public void Bytes_that_are_not_a_canonical_well_formed_receipt_are_refused(string json)
    {
        ToolException error = Assert.Throws<ToolException>(() => ToolReceiptCodec.Decode(Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.ToolReceiptInvalid, error.Code);
        Assert.Equal(ErrorClass.Integrity, error.Class);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
