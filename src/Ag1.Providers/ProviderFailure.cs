using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Secrets;

namespace Ag1.Providers;

/// <summary>
/// What a provider said about a failure, kept for the person who reads it (audit 2026-12-02, P3): the words of its error and the
/// id of the request. They are untrusted text from the network: every message passes the redactor, loses its control
/// characters and is cut at <see cref="Error.MaxMessageChars"/> characters; a request id is printable ASCII of at most
/// <see cref="Error.MaxRequestIdChars"/> characters or nothing. Neither ever decides a failure's class, which
/// <see cref="ProviderErrors"/> takes from the status and the type alone.
/// </summary>
internal static class ProviderFailure
{
    private const string Cut = "…";

    /// <summary>A failed response's body, read once and at most <see cref="ProviderErrors.MaxBodyBytes"/> of it: its type, its words and its request id.</summary>
    public static async Task<(string? Type, string? Words, string? RequestId)> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ProviderErrors.MaxBodyBytes);
        try
        {
            int length = 0;
            int read;
            while (length < ProviderErrors.MaxBodyBytes && (read = await body.ReadAsync(buffer.AsMemory(length, ProviderErrors.MaxBodyBytes - length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                length += read;
            }

            ReadOnlySpan<byte> bytes = buffer.AsSpan(0, length);
            (string? words, string? id) = Describe(bytes);
            return (ProviderErrors.TypeOf(bytes), words, id);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// The words and the request id of an error body: <c>error.message</c> and a top-level <c>request_id</c> of a JSON body, or the
    /// text of a body that is not JSON; each cleaned, and null when there is none.
    /// </summary>
    public static (string? Words, string? RequestId) Describe(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty)
        {
            return (null, null);
        }

        try
        {
            var reader = new Utf8JsonReader(utf8);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind == JsonValueKind.Object ? Describe(document.RootElement) : (null, null);
        }
        catch (JsonException)
        {
            // A proxy's page or a server's plain text: shown as words, cleaned and cut as any.
            return (Clean(Encoding.UTF8.GetString(utf8)), null);
        }
    }

    /// <summary>The words and the request id of a JSON error object, as a streamed <c>error</c> event or a failed response holds them.</summary>
    public static (string? Words, string? RequestId) Describe(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        string? words = root.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object
            && error.TryGetProperty("message", out JsonElement said) && said.ValueKind == JsonValueKind.String
                ? Clean(said.GetString())
                : null;
        string? id = root.TryGetProperty("request_id", out JsonElement request) && request.ValueKind == JsonValueKind.String ? RequestIdOf(request.GetString()) : null;
        return (words, id);
    }

    /// <summary>
    /// The type <see cref="ProviderErrors"/> gives a context overflow that its provider names only <c>invalid_request_error</c>
    /// (audit 2026-12-02, V3). It is no provider's word, so no provider can send it.
    /// </summary>
    public const string OverflowType = "invalid_request_error/prompt_too_long";

    private const string OverflowStart = "prompt is too long: ";

    /// <summary>
    /// Whether an error object's words are, whole, the sentence Anthropic answers a prompt longer than the window with:
    /// <c>prompt is too long: N tokens &gt; M maximum</c>, N and M whole numbers and N above M. Anything else, a sentence that only
    /// contains it or one with other words around it among them, is not.
    /// </summary>
    public static bool IsContextOverflow(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object || !error.TryGetProperty("message", out JsonElement said) || said.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string words = said.GetString()!;
        if (!words.StartsWith(OverflowStart, StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> rest = words.AsSpan(OverflowStart.Length);
        return Number(ref rest, out long prompt) && Take(ref rest, " tokens > ") && Number(ref rest, out long maximum) && Take(ref rest, " maximum") && rest.IsEmpty && prompt > maximum;
    }

    private static bool Number(ref ReadOnlySpan<char> text, out long value)
    {
        int digits = 0;
        while (digits < text.Length && digits < 12 && char.IsAsciiDigit(text[digits]))
        {
            digits++;
        }

        value = 0;
        if (digits == 0 || (digits < text.Length && char.IsAsciiDigit(text[digits])) || !long.TryParse(text[..digits], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        text = text[digits..];
        return true;
    }

    private static bool Take(ref ReadOnlySpan<char> text, string expected)
    {
        if (!text.StartsWith(expected, StringComparison.Ordinal))
        {
            return false;
        }

        text = text[expected.Length..];
        return true;
    }

    /// <summary>The request id a response's headers name: <c>request-id</c> (Anthropic) or <c>x-request-id</c> (OpenAI and most others).</summary>
    public static string? RequestIdOf(Ag1.Domain.Providers.EgressResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return RequestIdOf(response.Header("request-id")) ?? RequestIdOf(response.Header("x-request-id"));
    }

    /// <summary><paramref name="raw"/> when it is 1 to <see cref="Error.MaxRequestIdChars"/> printable ASCII characters without spaces; null otherwise.</summary>
    public static string? RequestIdOf(string? raw)
    {
        string? id = raw?.Trim();
        return id is { Length: > 0 and <= Error.MaxRequestIdChars } && id.All(static c => c is >= '!' and <= '~') ? id : null;
    }

    /// <summary>
    /// Untrusted words made fit to show: redacted first, so that a key a provider echoes is caught whole; every control character
    /// a space and every run of white space one; cut at <see cref="Error.MaxMessageChars"/> characters; null when nothing is left.
    /// </summary>
    public static string? Clean(string? words)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return null;
        }

        string redacted = Redactor.Shared.Redact(words);
        var clean = new StringBuilder(Math.Min(redacted.Length, Error.MaxMessageChars + 1));
        bool space = false;
        foreach (char c in redacted)
        {
            bool blank = char.IsWhiteSpace(c) || char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;
            if (blank)
            {
                space = clean.Length > 0;
                continue;
            }

            if (space)
            {
                clean.Append(' ');
                space = false;
            }

            clean.Append(c);
            if (clean.Length > Error.MaxMessageChars)
            {
                break;
            }
        }

        if (clean.Length == 0)
        {
            return null;
        }

        if (clean.Length <= Error.MaxMessageChars)
        {
            return clean.ToString();
        }

        // Never half of a surrogate pair.
        int kept = Error.MaxMessageChars - Cut.Length;
        kept -= char.IsHighSurrogate(clean[kept - 1]) ? 1 : 0;
        return clean.ToString(0, kept) + Cut;
    }
}
