using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Ipc;

// The bodies of the Host ↔ ToolHost methods (design spec §7.5).

/// <summary>The method and event names of the Host ↔ ToolHost channel.</summary>
public static class ToolHostMethods
{
    /// <summary>Host → ToolHost: run one tool.</summary>
    public const string Execute = "tool.execute";

    /// <summary>ToolHost → Host event: a piece of a running tool's output.</summary>
    public const string Output = "tool.output";

    /// <summary>ToolHost → Host: the response to <see cref="Execute"/>.</summary>
    public const string Result = "tool.result";

    /// <summary>Host → ToolHost: stop a running tool.</summary>
    public const string Cancel = "tool.cancel";

    /// <summary>The response to <see cref="Cancel"/>.</summary>
    public const string Ack = "ack";

    /// <summary>
    /// Host → ToolHost event, unanswered (plan revision 95, C39): end a background job's process tree at once, for the owner's
    /// stop. Like <see cref="Cancel"/> it carries no ticket, since it only takes something away; the exit is recorded after, by
    /// an operation of the session.
    /// </summary>
    public const string JobStop = "job.stop";

    /// <summary>Host → ToolHost: compute the workspace revision.</summary>
    public const string WorkspaceRevision = "workspace.revision";

    /// <summary>Host → ToolHost: the files that match globs, each with its digest (plan revision 39).</summary>
    public const string WorkspaceManifest = "workspace.manifest";

    /// <summary>
    /// ToolHost → Host event, with the id of a <see cref="WorkspaceRevision"/> or <see cref="WorkspaceManifest"/> request (2026-12-11): how
    /// far the reading has come. The Host waits for the answer while these keep coming, so a large workspace on a busy machine is
    /// read to its end, and stops a tool host that says nothing for its whole wait.
    /// </summary>
    public const string WorkspaceProgress = "workspace.progress";

    /// <summary>Either side: are you there.</summary>
    public const string Ping = "ping";

    /// <summary>The response to <see cref="Ping"/>.</summary>
    public const string Pong = "pong";
}

/// <summary>The body of <c>tool.execute</c>.</summary>
/// <param name="OpId">The operation.</param>
/// <param name="TicketId">The ticket consumed to start it.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="ArgsCanonical">The base64 of the arguments' AG1-CJ1 bytes.</param>
/// <param name="ArgsDigest"><c>SHA-256(tool ‖ 0x00 ‖ argsCanonical)</c>.</param>
/// <param name="ActionDigest">The digest of the authorised action.</param>
/// <param name="TimeoutMs">How long the tool may run.</param>
/// <param name="CommandDigest">
/// For a tool that starts a process, the digest of exactly what it may start (plan revision 29); the tool host starts
/// nothing whose own derivation has another digest.
/// </param>
public sealed record ToolExecuteBody(
    OperationId OpId,
    TicketId TicketId,
    string Tool,
    string ArgsCanonical,
    Sha256Digest ArgsDigest,
    Sha256Digest ActionDigest,
    int TimeoutMs,
    Sha256Digest? CommandDigest = null);

/// <summary>The body of a <c>tool.output</c> event.</summary>
/// <param name="OpId">The operation.</param>
/// <param name="Stream">The stream's name.</param>
/// <param name="ChunkBase64">At most 64 KiB, base64.</param>
/// <param name="Seq">The chunk's number within the call, from 0.</param>
public sealed record ToolOutputBody(OperationId OpId, string Stream, string ChunkBase64, long Seq);

/// <summary>The body of <c>tool.result</c>.</summary>
/// <param name="OpId">The operation.</param>
/// <param name="Status">How the execution ended.</param>
/// <param name="Receipt">The receipt.</param>
/// <param name="ResultDigest">The SHA-256 of the receipt's AG1-CJ1 bytes.</param>
/// <param name="ExitCode">The exit code of a command that ran to its end; absent otherwise.</param>
public sealed record ToolResultBody(OperationId OpId, ToolStatus Status, JsonElement Receipt, Sha256Digest ResultDigest, int? ExitCode = null);

/// <summary>The body of <c>tool.cancel</c>.</summary>
/// <param name="OpId">The operation to stop.</param>
public sealed record ToolCancelBody(OperationId OpId);

/// <summary>The body of the <c>job.stop</c> event (plan revision 95, C39).</summary>
/// <param name="JobId">The background job whose process and everything it started are ended.</param>
public sealed record JobStopBody(JobId JobId);

/// <summary>The body of <c>workspace.revision</c>.</summary>
/// <param name="Mode">How thoroughly to compute it.</param>
public sealed record WorkspaceRevisionBody(WorkspaceRevisionMode Mode);

/// <summary>The body of the response to <c>workspace.revision</c>.</summary>
/// <param name="Revision">The digest over the workspace's files.</param>
/// <param name="FileCount">How many files it covers.</param>
/// <param name="Bytes">Their total size.</param>
public sealed record WorkspaceRevisionResultBody(Sha256Digest Revision, long FileCount, long Bytes);

/// <summary>The body of a <c>workspace.progress</c> event (2026-12-11).</summary>
/// <param name="Files">How many files have been read so far.</param>
/// <param name="Bytes">How many bytes they hold.</param>
public sealed record WorkspaceProgressBody(long Files, long Bytes);

/// <summary>The body of <c>workspace.manifest</c> (P4.4 contract 9; plan revision 39, V5).</summary>
/// <param name="Globs">The globs, 1 to 64.</param>
public sealed record WorkspaceManifestBody(IReadOnlyList<string> Globs);

/// <summary>The body of the response to <c>workspace.manifest</c>.</summary>
/// <param name="Files">Every file not ignored that matches a glob, sorted by the UTF-8 bytes of its path.</param>
/// <param name="FileCount">How many files.</param>
/// <param name="Bytes">Their total size.</param>
public sealed record WorkspaceManifestResultBody(IReadOnlyList<ManifestFileBody> Files, long FileCount, long Bytes);

/// <summary>One file of a manifest.</summary>
/// <param name="Path">Its path relative to the workspace root.</param>
/// <param name="Sha256">The SHA-256 of its bytes, 64 lower-case hex digits.</param>
public sealed record ManifestFileBody(string Path, string Sha256);

/// <summary>The body of an <c>error</c> envelope.</summary>
/// <param name="Code">The stable error code.</param>
/// <param name="Message">One line of explanation; never a secret.</param>
public sealed record ErrorBody(string Code, string Message);

/// <summary>Converts between the tool host port's types and the bodies that carry them.</summary>
public static class ToolHostMessages
{
    /// <summary>The <c>tool.execute</c> body for a call.</summary>
    public static ToolExecuteBody ToBody(ToolHostCall call) => new(
        call.OperationId,
        call.TicketId,
        call.Tool,
        Convert.ToBase64String(call.ArgsCanonical.Span),
        call.ArgsDigest,
        call.ActionDigest,
        call.TimeoutMs,
        call.CommandDigest);

    /// <summary>The argument bytes a <c>tool.execute</c> body carries.</summary>
    /// <exception cref="FrameProtocolException">The field is not base64.</exception>
    public static byte[] ReadArguments(ToolExecuteBody body) => FromBase64(body.ArgsCanonical, "argsCanonical");

    /// <summary>The <c>tool.output</c> body for a chunk.</summary>
    public static ToolOutputBody ToBody(OperationId operationId, ToolOutputChunk chunk) =>
        new(operationId, chunk.Stream, Convert.ToBase64String(chunk.Data.Span), chunk.Seq);

    /// <summary>The chunk a <c>tool.output</c> body carries.</summary>
    /// <exception cref="FrameProtocolException">The chunk is not base64, is too large, or its stream has no name.</exception>
    public static ToolOutputChunk ReadChunk(ToolOutputBody body)
    {
        byte[] data = FromBase64(body.ChunkBase64, "chunkBase64");
        if (data.Length > ToolOutputChunk.MaxBytes || body.Stream.Length is 0 or > 32 || body.Seq < 0)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "A tool output chunk is at most 64 KiB of a named stream.");
        }

        return new ToolOutputChunk(body.Stream, data, body.Seq);
    }

    /// <summary>The <c>tool.result</c> body for a receipt in canonical form.</summary>
    public static ToolResultBody ToBody(OperationId operationId, ToolStatus status, int? exitCode, ReadOnlySpan<byte> canonicalReceipt)
    {
        using JsonDocument document = JsonDocument.Parse(canonicalReceipt.ToArray());
        return new ToolResultBody(operationId, status, document.RootElement.Clone(), ToolReceiptCodec.Digest(canonicalReceipt), exitCode);
    }

    /// <summary>
    /// The result a <c>tool.result</c> body carries. The receipt is brought back to its canonical bytes and must
    /// hash to the digest the tool host named.
    /// </summary>
    /// <exception cref="ToolException">The receipt is not canonical JSON material, or its digest is not the one named.</exception>
    public static ToolHostResult ReadResult(ToolResultBody body)
    {
        byte[] canonical;
        try
        {
            canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(body.Receipt.GetRawText()));
        }
        catch (CanonicalJsonException error)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The tool host's receipt cannot be written in canonical form.", error);
        }

        if (body.Status == ToolStatus.None || ToolReceiptCodec.Digest(canonical) != body.ResultDigest)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The tool host's receipt does not hash to the digest it names.");
        }

        return new ToolHostResult(body.Status, body.ExitCode, canonical, body.ResultDigest);
    }

    private static byte[] FromBase64(string text, string field)
    {
        byte[] bytes = new byte[(text.Length / 4 * 3) + 3];
        return Convert.TryFromBase64String(text, bytes, out int written)
            ? bytes[..written]
            : throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, $"'{field}' is not base64.");
    }
}
