using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// The three digest formulas of design spec §7.11. Encodings fixed here: identifiers and digests enter the
/// action digest in their text forms, the tier by its enumeration name, the mutation counter as a JSON integer;
/// the idempotency key hashes the identifiers' UTF-8 text and the arguments digest's 32 raw bytes.
/// </summary>
public static class ActionDigests
{
    private const int MaxNameLength = 256;

    /// <summary><c>SHA-256(tool ‖ 0x00 ‖ AG1-CJ1(arguments))</c>.</summary>
    /// <exception cref="CanonicalJsonException">The arguments are not acceptable JSON.</exception>
    /// <exception cref="MalformedValueException">The tool name is empty, too long or contains a control character.</exception>
    public static Sha256Digest ComputeArgsDigest(string tool, ReadOnlySpan<byte> argumentsJson)
    {
        RequireName(tool, nameof(tool));
        byte[] canonical = CanonicalJson.Canonicalize(argumentsJson);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(tool));
        hash.AppendData([0]);
        hash.AppendData(canonical);
        return Finish(hash);
    }

    /// <summary>
    /// The digest of the canonical JSON object holding the eight facts of <paramref name="action"/>, and its
    /// <c>commandDigest</c> when it starts a process (plan revision 29).
    /// </summary>
    /// <exception cref="MalformedValueException">The tool name is malformed or no tier is assigned.</exception>
    public static Sha256Digest ComputeActionDigest(ActionDescriptor action)
    {
        RequireName(action.Tool, nameof(action));
        if (action.Tier == ContainmentTier.None || !Enum.IsDefined(action.Tier))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "An action must name one of the four trust tiers.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(action.WorkspaceMutationSeq, nameof(action));

        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("argsDigest", action.ArgsDigest.ToString());
            if (action.CommandDigest is { } command)
            {
                writer.WriteString("commandDigest", command.ToString());
            }

            writer.WriteString("operationId", action.OperationId.ToString());
            writer.WriteString("policyRevision", action.PolicyRevision.ToString());
            writer.WriteString("sessionId", action.SessionId.ToString());
            writer.WriteString("tier", action.Tier.ToString());
            writer.WriteString("tool", action.Tool);
            writer.WriteString("workspaceId", action.WorkspaceId.ToString());
            writer.WriteNumber("workspaceMutationSeq", action.WorkspaceMutationSeq);
            writer.WriteEndObject();
        }

        // The writer's escaping is not the canonical one, so the bytes are always passed through AG1-CJ1.
        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }

    /// <summary>
    /// The id a model's call is keyed by (audit 2026-12-02 K9): <c>r&lt;request&gt;:</c> and the call's own id, since a server may
    /// give the calls of every answer of a turn the same ids (<c>call_0</c>); <paramref name="request"/> is the turn's request,
    /// counted from 1, whose answer made the call. A key's call id has at most 256 characters, so a longer one is given by the
    /// SHA-256 of its UTF-8 as lower-case hex. The Kernel keys operations by it and the Host links calls to them by it.
    /// </summary>
    public static string KeyedCallId(string modelToolCallId, int request)
    {
        ArgumentNullException.ThrowIfNull(modelToolCallId);
        string prefix = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"r{request}:");
        return prefix.Length + modelToolCallId.Length <= MaxNameLength ? prefix + modelToolCallId : prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(modelToolCallId)));
    }

    /// <summary>
    /// The id of the host-control replay of a shell call the sandbox stopped. It stays inside a key's 256-character call-id
    /// limit, so the Kernel's result resolver and the Host's read-only conversation view can find the same operation.
    /// </summary>
    public static string FullRightsCallId(string callId)
    {
        ArgumentNullException.ThrowIfNull(callId);
        const string suffix = "/full-rights";
        return callId.Length + suffix.Length <= MaxNameLength
            ? callId + suffix
            : "full-rights:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(callId)));
    }

    /// <summary><c>SHA-256("op" ‖ 0x00 ‖ sessionId ‖ 0x00 ‖ turnId ‖ 0x00 ‖ modelToolCallId ‖ 0x00 ‖ argsDigest)</c>.</summary>
    /// <exception cref="MalformedValueException">The model's tool-call id is empty, too long or contains a control character.</exception>
    public static Sha256Digest ComputeIdempotencyKey(
        SessionId sessionId,
        TurnId turnId,
        string modelToolCallId,
        Sha256Digest argsDigest)
    {
        RequireName(modelToolCallId, nameof(modelToolCallId));
        Span<byte> digestBytes = stackalloc byte[Sha256Digest.ByteLength];
        argsDigest.CopyTo(digestBytes);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("op"u8);
        hash.AppendData([0]);
        hash.AppendData(Encoding.UTF8.GetBytes(sessionId.ToString()));
        hash.AppendData([0]);
        hash.AppendData(Encoding.UTF8.GetBytes(turnId.ToString()));
        hash.AppendData([0]);
        hash.AppendData(Encoding.UTF8.GetBytes(modelToolCallId));
        hash.AppendData([0]);
        hash.AppendData(digestBytes);
        return Finish(hash);
    }

    private static Sha256Digest Finish(IncrementalHash hash)
    {
        Span<byte> digest = stackalloc byte[Sha256Digest.ByteLength];
        hash.GetHashAndReset(digest);
        return new Sha256Digest(digest);
    }

    /// <summary>A name is hashed next to a 0x00 separator, so it must not contain one; control characters are refused outright.</summary>
    private static void RequireName(string value, string parameterName)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxNameLength)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"'{parameterName}' must be 1 to {MaxNameLength} characters.");
        }

        foreach (char c in value)
        {
            if (char.IsControl(c) || char.IsSurrogate(c))
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, $"'{parameterName}' contains a control or surrogate character.");
            }
        }
    }
}
