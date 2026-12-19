using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>design spec §7.5: the bodies of the Host ↔ ToolHost methods, exactly as the table names them.</summary>
public sealed class ToolHostMessagesTests
{
    private const string Op = "opn_00000000000000000000000000000001";
    private const string Tkt = "tkt_00000000000000000000000000000003";
    private static readonly OperationId Operation = new(1);
    private static readonly Sha256Digest D1 = Sha256Digest.Compute("1"u8);
    private static readonly Sha256Digest D2 = Sha256Digest.Compute("2"u8);
    private static readonly byte[] Arguments = "{\"path\":\"a.txt\"}"u8.ToArray();

    private static ToolHostCall Call() => new(
        new SessionId(7), new WorkspaceId(8), ContainmentTier.ReadOnly, Operation, new TicketId(3), "read", Arguments, D1, D2, TimeoutMs: 120_000);

    [Fact]
    public void Tool_execute_carries_the_fields_of_the_contract_and_the_exact_argument_bytes()
    {
        ToolExecuteBody body = ToolHostMessages.ToBody(Call());

        string json = IpcBody.Encode(body).GetRawText();
        ToolExecuteBody read = IpcBody.Decode<ToolExecuteBody>(Json(json));

        Assert.Equal(
            "{\"opId\":\"" + Op + "\",\"ticketId\":\"" + Tkt + "\",\"tool\":\"read\",\"argsCanonical\":\"" + Convert.ToBase64String(Arguments)
            + "\",\"argsDigest\":\"" + D1 + "\",\"actionDigest\":\"" + D2 + "\",\"timeoutMs\":120000}",
            json);
        Assert.Equal(body, read);
        Assert.Equal(Arguments, ToolHostMessages.ReadArguments(read));
        Assert.Throws<FrameProtocolException>(() => ToolHostMessages.ReadArguments(body with { ArgsCanonical = "not base64!" }));
    }

    [Fact]
    public void Tool_output_carries_a_named_chunk_of_at_most_64_KiB()
    {
        var chunk = new ToolOutputChunk(ToolStreams.Output, "hello\n"u8.ToArray(), Seq: 4);

        ToolOutputBody body = ToolHostMessages.ToBody(Operation, chunk);
        ToolOutputChunk read = ToolHostMessages.ReadChunk(IpcBody.Decode<ToolOutputBody>(IpcBody.Encode(body)));

        Assert.Equal("{\"opId\":\"" + Op + "\",\"stream\":\"output\",\"chunkBase64\":\"aGVsbG8K\",\"seq\":4}", IpcBody.Encode(body).GetRawText());
        Assert.Equal((chunk.Stream, chunk.Seq), (read.Stream, read.Seq));
        Assert.Equal(chunk.Data.ToArray(), read.Data.ToArray());
        Assert.Equal(ToolOutputChunk.MaxBytes, ToolHostMessages.ReadChunk(body with { ChunkBase64 = Convert.ToBase64String(new byte[ToolOutputChunk.MaxBytes]) }).Data.Length);
        Assert.Throws<FrameProtocolException>(() => ToolHostMessages.ReadChunk(body with { ChunkBase64 = Convert.ToBase64String(new byte[ToolOutputChunk.MaxBytes + 1]) }));
        Assert.Throws<FrameProtocolException>(() => ToolHostMessages.ReadChunk(body with { ChunkBase64 = "?" }));
        Assert.Throws<FrameProtocolException>(() => ToolHostMessages.ReadChunk(body with { Stream = string.Empty }));
        Assert.Throws<FrameProtocolException>(() => ToolHostMessages.ReadChunk(body with { Seq = -1 }));
    }

    [Theory]
    [InlineData("shell", "null", null)]
    [InlineData("shell", "0", 0)]
    [InlineData("shell", "1", 1)]
    [InlineData("shell", "-1", -1)]
    [InlineData("job", "1", null)]
    public void Shell_exit_is_separate_from_operation_completion(string tool, string json, int? expected)
    {
        var receipt = new ToolReceipt(tool, EffectCertainty.None, null, null, [], Json("{\"exitCode\":" + json + "}"));
        Assert.Equal(expected, receipt.ShellExitCode());
    }

    [Fact]
    public void Tool_result_carries_the_receipt_and_the_digest_of_its_canonical_bytes()
    {
        byte[] receipt = ToolReceiptCodec.Encode(new ToolReceipt("shell", EffectCertainty.None, null, null, [], Json("""{"text":"é <b> \" \\"}""")));

        ToolResultBody body = ToolHostMessages.ToBody(Operation, ToolStatus.TimedOut, exitCode: null, receipt);
        string json = IpcBody.Encode(body).GetRawText();
        ToolHostResult result = ToolHostMessages.ReadResult(IpcBody.Decode<ToolResultBody>(Json(json)));

        Assert.Contains("\"status\":\"timedOut\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("exitCode", json, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.TimedOut, (int?)null, Sha256Digest.Compute(receipt)), (result.Status, result.ExitCode, result.ResultDigest));
        Assert.Equal(receipt, result.Receipt.ToArray());
        Assert.Equal(3, ToolHostMessages.ReadResult(ToolHostMessages.ToBody(Operation, ToolStatus.Succeeded, 3, receipt)).ExitCode);
    }

    [Fact]
    public void A_result_whose_receipt_does_not_hash_to_the_named_digest_is_refused()
    {
        byte[] receipt = ToolReceiptCodec.Encode(new ToolReceipt("ls", EffectCertainty.None, null, null, [], Json("{}")));
        ToolResultBody body = ToolHostMessages.ToBody(Operation, ToolStatus.Succeeded, null, receipt);

        ToolException wrongDigest = Assert.Throws<ToolException>(() => ToolHostMessages.ReadResult(body with { ResultDigest = D1 }));
        ToolException noStatus = Assert.Throws<ToolException>(() => ToolHostMessages.ReadResult(body with { Status = ToolStatus.None }));
        ToolException duplicate = Assert.Throws<ToolException>(() => ToolHostMessages.ReadResult(body with { Receipt = Json("""{"a":1,"a":2}""") }));

        Assert.Equal(ErrorCodes.ToolReceiptInvalid, wrongDigest.Code);
        Assert.Equal(ErrorCodes.ToolReceiptInvalid, noStatus.Code);
        Assert.Equal(ErrorCodes.ToolReceiptInvalid, duplicate.Code);
    }

    [Theory]
    [InlineData(ToolStatus.Succeeded, "succeeded")]
    [InlineData(ToolStatus.Failed, "failed")]
    [InlineData(ToolStatus.Cancelled, "cancelled")]
    [InlineData(ToolStatus.TimedOut, "timedOut")]
    [InlineData(ToolStatus.OutputLimit, "outputLimit")]
    public void A_status_is_spelled_in_camel_case_and_read_only_in_that_spelling(ToolStatus status, string spelling)
    {
        var body = new ToolResultBody(Operation, status, Json("{}"), D1);

        string json = IpcBody.Encode(body).GetRawText();

        Assert.Contains($"\"status\":\"{spelling}\"", json, StringComparison.Ordinal);
        Assert.Equal(status, IpcBody.Decode<ToolResultBody>(Json(json)).Status);
        Assert.Throws<FrameProtocolException>(() => IpcBody.Decode<ToolResultBody>(Json(json.Replace(spelling, status.ToString().ToUpperInvariant(), StringComparison.Ordinal))));
        Assert.Throws<FrameProtocolException>(() => IpcBody.Decode<ToolResultBody>(Json(json.Replace("\"" + spelling + "\"", "1", StringComparison.Ordinal))));
    }

    [Fact]
    public void The_remaining_bodies_have_the_shape_the_contract_names()
    {
        Assert.Equal("{\"opId\":\"" + Op + "\"}", IpcBody.Encode(new ToolCancelBody(Operation)).GetRawText());
        Assert.Equal("{\"mode\":\"stat\"}", IpcBody.Encode(new WorkspaceRevisionBody(WorkspaceRevisionMode.Stat)).GetRawText());
        Assert.Equal(WorkspaceRevisionMode.Content, IpcBody.Decode<WorkspaceRevisionBody>(Json("""{"mode":"content"}""")).Mode);
        Assert.Equal(
            "{\"revision\":\"" + D1 + "\",\"fileCount\":12,\"bytes\":3400}",
            IpcBody.Encode(new WorkspaceRevisionResultBody(D1, 12, 3_400)).GetRawText());
        Assert.Equal(new ErrorBody("AG1-IPC-002", "unknown method"), IpcBody.Decode<ErrorBody>(IpcBody.Encode(new ErrorBody("AG1-IPC-002", "unknown method"))));
    }

    [Theory]
    [InlineData("""{"mode":"Stat"}""")]
    [InlineData("""{"mode":"none"}""")]
    [InlineData("""{"mode":"stat","extra":true}""")]
    [InlineData("""{"mode":"stat","mode":"content"}""")]
    [InlineData("""{}""")]
    public void A_body_that_does_not_match_its_schema_is_a_protocol_error(string json)
    {
        FrameProtocolException error = Assert.Throws<FrameProtocolException>(() => IpcBody.Decode<WorkspaceRevisionBody>(Json(json)));

        Assert.Equal(ErrorCodes.EnvelopeInvalid, error.Code);
    }

    [Fact]
    public void A_missing_body_and_a_type_that_is_no_body_are_refused()
    {
        Assert.Equal(ErrorCodes.EnvelopeInvalid, Assert.Throws<FrameProtocolException>(() => IpcBody.Decode<ToolCancelBody>(null)).Code);
        Assert.Throws<NotSupportedException>(() => IpcBody.Encode(new StringBuilder()));
        Assert.Throws<NotSupportedException>(() => IpcBody.Decode<StringBuilder>(Json("{}")));
    }

    [Fact]
    public void The_method_names_are_those_of_the_contract()
    {
        Assert.Equal(
            ["tool.execute", "tool.output", "tool.result", "tool.cancel", "ack", "workspace.revision", "ping", "pong"],
            [ToolHostMethods.Execute, ToolHostMethods.Output, ToolHostMethods.Result, ToolHostMethods.Cancel, ToolHostMethods.Ack, ToolHostMethods.WorkspaceRevision, ToolHostMethods.Ping, ToolHostMethods.Pong]);
        Assert.Equal(("host", "toolhost"), (IpcProtocol.HostRole, IpcProtocol.ToolHostRole));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = true });
        return document.RootElement.Clone();
    }
}
