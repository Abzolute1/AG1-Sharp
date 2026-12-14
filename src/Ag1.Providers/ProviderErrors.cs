using System.Buffers;
using System.Collections.Frozen;
using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Providers;

/// <summary>
/// The class and code of a provider's failure, by the HTTP status and the JSON <c>error.type</c> only, never by the
/// words of its message (design spec P5.4 contract 8; plan revision 62, design notes C5;
/// plan revision 63, design notes C4).
/// The authentication statuses decide first, then a type this table knows, then the other statuses. What none of them
/// names is rejected and not retried.
/// </summary>
public static class ProviderErrors
{
    /// <summary>The most of an error body that is read for its type.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    private static readonly FrozenDictionary<string, ErrorCode> ByType = new Dictionary<string, ErrorCode>(StringComparer.Ordinal)
    {
        ["rate_limit_error"] = ErrorCodes.ProviderTransient,
        ["overloaded_error"] = ErrorCodes.ProviderTransient,
        ["api_error"] = ErrorCodes.ProviderTransient,
        ["request_too_large"] = ErrorCodes.ProviderCapacity,
        [ProviderFailure.OverflowType] = ErrorCodes.ProviderCapacity,
        ["invalid_request_error"] = ErrorCodes.ProviderRejected,
        ["not_found_error"] = ErrorCodes.ProviderRejected,
        ["authentication_error"] = ErrorCodes.ProviderAuthentication,
        ["permission_error"] = ErrorCodes.ProviderAuthentication,
        ["billing_error"] = ErrorCodes.ProviderAuthentication,

        // The types OpenAI-compatible servers, llama.cpp among them, put in error.type (plan revision 63, C4).
        ["server_error"] = ErrorCodes.ProviderTransient,
        // llama.cpp says unavailable_error, with 503, only while it loads its model (2026-12-04, D-P8-74).
        ["unavailable_error"] = ErrorCodes.ProviderLoading,
        ["exceed_context_size_error"] = ErrorCodes.ProviderCapacity,
        ["not_supported_error"] = ErrorCodes.ProviderRejected,
        ["insufficient_quota"] = ErrorCodes.ProviderAuthentication,

        // The codes OpenAI's Responses API puts in a streamed error and a failed response's error (native adapters of 2026-12-03).
        ["rate_limit_exceeded"] = ErrorCodes.ProviderTransient,
        ["context_length_exceeded"] = ErrorCodes.ProviderCapacity,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The code of a failure with <paramref name="status"/>, when it came by HTTP, and <paramref name="type"/>, when the body named one.</summary>
    public static ErrorCode Classify(int? status, string? type)
    {
        // The authentication statuses decide first: a hosted service answers a bad key with 401 and invalid_request_error (C4).
        if (status is 401 or 402 or 403)
        {
            return ErrorCodes.ProviderAuthentication;
        }

        if (type is not null && ByType.TryGetValue(type, out ErrorCode known))
        {
            return known;
        }

        return status switch
        {
            429 or 500 or 502 or 503 or 504 or 529 => ErrorCodes.ProviderTransient,
            413 => ErrorCodes.ProviderCapacity,
            401 or 402 or 403 => ErrorCodes.ProviderAuthentication,
            _ => ErrorCodes.ProviderRejected,
        };
    }

    /// <summary>
    /// The <c>error.type</c> of an error body, reading at most <see cref="MaxBodyBytes"/> of it; null when the body is
    /// not such JSON. The message is never read.
    /// </summary>
    public static async Task<string?> ReadTypeAsync(Stream body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxBodyBytes);
        try
        {
            int length = 0;
            int read;
            while (length < MaxBodyBytes && (read = await body.ReadAsync(buffer.AsMemory(length, MaxBodyBytes - length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                length += read;
            }

            return TypeOf(buffer.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>The <c>error.type</c> of a JSON payload of the form <c>{"error":{"type":...}}</c>, or null.</summary>
    public static string? TypeOf(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8Json);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return TypeOf(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The <c>error.type</c> of a JSON error object, or null. One type is told apart further (audit 2026-12-02, V3): Anthropic answers
    /// a prompt longer than the model's window with <c>invalid_request_error</c>, the type of every other bad request, and this one
    /// is a context overflow. <see cref="ProviderFailure.OverflowType"/> names it when <see cref="ProviderFailure"/>, the one reader
    /// of a failure's words, finds the API's fixed sentence for it, whole and anchored; nothing else of the words is read.
    /// </summary>
    public static string? TypeOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("error", out JsonElement error)
            || error.ValueKind != JsonValueKind.Object
            || !error.TryGetProperty("type", out JsonElement type)
            || type.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? named = type.GetString();
        return string.Equals(named, InvalidRequest, StringComparison.Ordinal) && ProviderFailure.IsContextOverflow(error) ? ProviderFailure.OverflowType : named;
    }

    private const string InvalidRequest = "invalid_request_error";
}
