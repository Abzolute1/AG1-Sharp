using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Model;

/// <summary>
/// The byte forms of the model contract: canonical JSON of each part of a request, the request digest built
/// from them, and the event list of a response as it is stored and replayed.
/// </summary>
/// <remarks>
/// A request can be far larger than the 1 MiB that one canonical JSON document may be, so its digest is taken
/// over a small summary document that names the digest of each part: the system prompt, the tool definitions and
/// the messages. The messages enter as one digest over their own digests in order, so the summary has a fixed
/// size however long the conversation is, and a request that only appends messages changes only that part.
/// </remarks>
public static class ModelCodec
{
    /// <summary>The canonical JSON of one message.</summary>
    /// <exception cref="CanonicalJsonException">The message is larger than one canonical document may be.</exception>
    public static byte[] EncodeMessage(ModelMessage message) =>
        CanonicalJson.Canonicalize(JsonSerializer.SerializeToUtf8Bytes(message, ModelJsonContext.Default.ModelMessage));

    /// <summary>The canonical JSON of a tool surface.</summary>
    public static byte[] EncodeTools(IReadOnlyList<ToolDefinition> tools) =>
        CanonicalJson.Canonicalize(JsonSerializer.SerializeToUtf8Bytes(tools, ModelJsonContext.Default.IReadOnlyListToolDefinition));

    /// <summary>Reads one message from its canonical JSON: the inverse of <see cref="EncodeMessage"/>.</summary>
    /// <exception cref="MalformedValueException">The bytes are not a well-formed message.</exception>
    public static ModelMessage DecodeMessage(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8Json, ModelJsonContext.Default.ModelMessage)
                ?? throw new MalformedValueException(ErrorCodes.TextMalformed, "A message is a JSON object.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "The stored message is not well-formed.", error);
        }
    }

    /// <summary>Reads a tool surface from its canonical JSON: the inverse of <see cref="EncodeTools"/>.</summary>
    /// <exception cref="MalformedValueException">The bytes are not a well-formed list of tool definitions.</exception>
    public static IReadOnlyList<ToolDefinition> DecodeTools(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8Json, ModelJsonContext.Default.IReadOnlyListToolDefinition)
                ?? throw new MalformedValueException(ErrorCodes.TextMalformed, "A tool surface is a JSON array.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "The stored tool definitions are not well-formed.", error);
        }
    }

    /// <summary>The digest of one message's canonical JSON.</summary>
    public static Sha256Digest MessageDigest(ModelMessage message) => Sha256Digest.Compute(EncodeMessage(message));

    /// <summary>The digest of the system prompt.</summary>
    public static Sha256Digest SystemDigest(string system) => Sha256Digest.Compute(Encoding.UTF8.GetBytes(system));

    /// <summary>The digest that identifies exactly this request.</summary>
    public static Sha256Digest RequestDigest(ModelRequest request) => Sha256Digest.Compute(EncodeSummary(request));

    /// <summary>
    /// The canonical summary document of a request: its scalar settings and the digest of each of its parts. This
    /// is what <see cref="RequestDigest"/> hashes, and what a failed comparison shows.
    /// </summary>
    public static byte[] EncodeSummary(ModelRequest request) => EncodeSummary(
        request.Effort,
        request.MaxOutputTokens,
        request.Messages.Count,
        MessagesDigest(request.Messages),
        SystemDigest(request.System),
        Sha256Digest.Compute(EncodeTools(request.Tools)),
        request.Instructions is { } instructions ? SystemDigest(instructions) : null);

    /// <summary>
    /// The summary document from the digests of a request's parts, for a caller that keeps them: a request that
    /// only appends messages to the one before then costs no more than the new messages. The project's instructions
    /// are named only when the request has them (2026-12-10), so a request without them has the digest it always had.
    /// </summary>
    public static byte[] EncodeSummary(ModelEffort effort, int maxOutputTokens, int messageCount, Sha256Digest messages, Sha256Digest system, Sha256Digest tools, Sha256Digest? instructions = null)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("effort", effort.ToString());
            if (instructions is { } project)
            {
                writer.WriteString("instructions", project.ToString());
            }

            writer.WriteNumber("maxOutputTokens", maxOutputTokens);
            writer.WriteNumber("messageCount", messageCount);
            writer.WriteString("messages", messages.ToString());
            writer.WriteString("system", system.ToString());
            writer.WriteString("tools", tools.ToString());
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.WrittenSpan);
    }
    /// <summary>
    /// The request as text for a person comparing two runs: the summary document, then one line per message with
    /// its digest and the beginning of its canonical form. Two requests have the same description when they have
    /// the same digest; when they differ, the first line that differs shows where.
    /// </summary>
    [DisplayOnly]
    public static string Describe(ModelRequest request)
    {
        const int Shown = 160;
        var text = new StringBuilder();
        text.Append(Encoding.UTF8.GetString(EncodeSummary(request))).Append('\n');
        for (int index = 0; index < request.Messages.Count; index++)
        {
            byte[] message = EncodeMessage(request.Messages[index]);
            string start = Encoding.UTF8.GetString(message.AsSpan(0, Math.Min(message.Length, Shown)));
            text.Append(CultureInfo.InvariantCulture, $"message {index} {Sha256Digest.Compute(message)} {message.Length} bytes: {start}").Append('\n');
        }

        return text.ToString();
    }

    /// <summary>One digest over the digests of the messages, in order.</summary>
    public static Sha256Digest MessagesDigest(IReadOnlyList<ModelMessage> messages) => MessagesDigest(messages.Select(MessageDigest));

    /// <summary>One digest over message digests that were computed before, in order.</summary>
    public static Sha256Digest MessagesDigest(IEnumerable<Sha256Digest> messageDigests)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> one = stackalloc byte[Sha256Digest.ByteLength];
        foreach (Sha256Digest digest in messageDigests)
        {
            digest.CopyTo(one);
            hash.AppendData(one);
        }

        hash.GetHashAndReset(one);
        return new Sha256Digest(one);
    }

    /// <summary>The events of one response as a JSON array, the form in which a response is stored.</summary>
    public static byte[] EncodeEvents(IReadOnlyList<ModelEvent> events) =>
        JsonSerializer.SerializeToUtf8Bytes(events, ModelJsonContext.Default.IReadOnlyListModelEvent);

    /// <summary>Reads the events of one response from a JSON array.</summary>
    /// <exception cref="MalformedValueException">The bytes are not an array of well-formed events.</exception>
    public static IReadOnlyList<ModelEvent> DecodeEvents(ReadOnlySpan<byte> utf8Json)
    {
        IReadOnlyList<ModelEvent>? events;
        try
        {
            events = JsonSerializer.Deserialize(utf8Json, ModelJsonContext.Default.IReadOnlyListModelEvent);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            // An object without its kind is reported by the serializer as unsupported, not as malformed JSON.
            throw new MalformedValueException(ErrorCodes.TextMalformed, "The response events are not well-formed.", error);
        }

        return events is not null && !events.Contains(null!)
            ? events
            : throw new MalformedValueException(ErrorCodes.TextMalformed, "A response is an array of events.");
    }

    /// <summary>Reads one event from a JSON object.</summary>
    /// <exception cref="MalformedValueException">The object is not a well-formed event.</exception>
    public static ModelEvent DecodeEvent(JsonElement element)
    {
        try
        {
            return element.Deserialize(ModelJsonContext.Default.ModelEvent)
                ?? throw new MalformedValueException(ErrorCodes.TextMalformed, "An event is a JSON object.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "The event is not well-formed.", error);
        }
    }
}
