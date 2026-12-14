using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The exact count of a local server's own tokenizer (design spec P5.4 contract 10, AS-21, T-72; plan revision 65,
/// design notes C4): <c>POST /tokenize</c> with <c>{"content": text}</c>, as llama.cpp's
/// server answers it, read as the length of its <c>tokens</c> array. It only asks: it never starts, stops or configures the
/// server. Anything but a well-formed answer in time is no count, and the estimate stands; only the caller's cancellation
/// propagates.
/// </summary>
/// <param name="egress">The egress the request goes through.</param>
/// <param name="time">The clock its wait is measured on.</param>
public sealed class LocalTokenizer(IEgressClient egress, TimeProvider time) : ITokenCounter
{
    /// <summary>The longest wait for the whole answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The most bytes an answer may have for each byte of the text counted, and those it may have besides. A token id
    /// with its separator fits in 8 bytes, and a text has no more tokens than bytes, beyond a few of the model's own.
    /// </summary>
    public const int BytesPerTextByte = 16, BytesBesides = 4_096;

    private readonly IEgressClient _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <inheritdoc />
    /// <remarks>Only a valid local OpenAI-compatible profile is asked; for any other the answer is null and nothing is sent.</remarks>
    public async Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.Local || profile.Protocol != ProviderProtocol.OpenAiCompat || profile.Check() is not null)
        {
            return null;
        }

        int textBytes = Encoding.UTF8.GetByteCount(text);
        var request = new EgressRequest("POST", OpenAiRequest.Endpoint(profile, "/tokenize"), [new("content-type", "application/json")], [], Body(text), EgressScope.Of(profile));
        using var timer = new CancellationTokenSource(Timeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            EgressResponse response = await _egress.SendAsync(request, linked.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                if (response.Status != 200)
                {
                    return null;
                }

                byte[]? body = await ReadAsync(response.Body, BytesBesides + ((long)BytesPerTextByte * textBytes), linked.Token).ConfigureAwait(false);
                return body is null ? null : Count(body);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Ag1Exception)
        {
            return null;
        }
        catch (IOException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>The request's body: <c>{"content": text}</c>.</summary>
    public static byte[] Body(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("content", text);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The number of tokens an answer names: the length of its one <c>tokens</c> member, an array of whole numbers 0 or
    /// more. Null for anything else.
    /// </summary>
    public static int? Count(ReadOnlySpan<byte> body)
    {
        var reader = new Utf8JsonReader(body);
        int? count = null;
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool tokens = reader.ValueTextEquals("tokens"u8);
                if (!reader.Read())
                {
                    return null;
                }

                if (!tokens)
                {
                    reader.Skip();
                }
                else if (count is not null || (count = Elements(ref reader)) is null)
                {
                    return null;
                }
            }

            return reader.TokenType == JsonTokenType.EndObject && !reader.Read() ? count : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? Elements(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return null;
        }

        int count = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out long id) || id < 0)
            {
                return null;
            }

            count++;
        }

        return reader.TokenType == JsonTokenType.EndArray ? count : null;
    }

    /// <summary>The whole body, or null when it has more than <paramref name="limit"/> bytes.</summary>
    private static async Task<byte[]?> ReadAsync(Stream body, long limit, CancellationToken cancellationToken)
    {
        var read = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[16 * 1024];
        int got;
        while ((got = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (read.WrittenCount + (long)got > limit)
            {
                return null;
            }

            read.Write(chunk.AsSpan(0, got));
        }

        return read.WrittenSpan.ToArray();
    }
}
