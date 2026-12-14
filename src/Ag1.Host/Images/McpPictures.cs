using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Images;

/// <summary>
/// The pictures of an MCP tool's result (images out of 2026-12-05, row D-P8-111, owed by row D-P8-78): each <c>image</c> content item of
/// the response the call's artifact keeps whole, judged by its bytes and kept in the blob store by <see cref="PictureKeeper"/> within the
/// same caps as an answer's pictures, so the transcript shows it with its call. A response never changes, so each is read once and its
/// pictures remembered. Showing them to the owner is all this does; what the model is given of the result is the Kernel's.
/// </summary>
internal sealed class McpPictures(IBlobStore blobs, PictureKeeper keeper)
{
    /// <summary>The prefix of the key of an MCP result's picture, before its number from 1.</summary>
    public const string Prefix = "mcp-image:";

    /// <summary>The largest response read for its pictures: 64 MiB.</summary>
    public const long MaxResponseBytes = 64L * 1024 * 1024;

    private const int MostRemembered = 256;

    private readonly ConcurrentDictionary<Sha256Digest, IReadOnlyList<ConversationImageBody>> _read = new();

    /// <summary>The pictures of the response stored as <paramref name="response"/>; null when it holds none or cannot be read.</summary>
    public async Task<IReadOnlyList<ConversationImageBody>?> OfAsync(Sha256Digest response, CancellationToken cancellationToken)
    {
        if (_read.TryGetValue(response, out IReadOnlyList<ConversationImageBody>? known))
        {
            return known.Count == 0 ? null : known;
        }

        IReadOnlyList<ConversationImageBody> pictures;
        try
        {
            pictures = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unreadable) when (unreadable is IOException or BlobException or JsonException or FormatException)
        {
            return null;
        }

        if (_read.Count >= MostRemembered)
        {
            _read.Clear();
        }

        _read[response] = pictures;
        return pictures.Count == 0 ? null : pictures;
    }

    private async Task<IReadOnlyList<ConversationImageBody>> ReadAsync(Sha256Digest response, CancellationToken cancellationToken)
    {
        byte[]? bytes;
        Stream stored = await blobs.OpenReadAsync(response, cancellationToken).ConfigureAwait(false);
        await using (stored.ConfigureAwait(false))
        {
            bytes = await ImageBytes.ReadAtMostAsync(stored, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        }

        if (bytes is null)
        {
            return [];
        }

        var found = new List<(string Key, string Data)>();
        using (JsonDocument document = JsonDocument.Parse(bytes))
        {
            foreach (JsonElement item in Content(document.RootElement) is { } content ? content.EnumerateArray() : default)
            {
                if (item.ValueKind == JsonValueKind.Object && Text(item, "type") is "image" && Text(item, "data") is { } data)
                {
                    found.Add((Prefix + (found.Count + 1).ToString(CultureInfo.InvariantCulture), data));
                }
            }
        }

        var pictures = new List<ConversationImageBody>(found.Count);
        foreach ((string key, string data) in found)
        {
            AnswerImage kept = pictures.Count >= AnswerPictures.MostPerAnswer
                ? new AnswerImage(key, Problem: AnswerPictureWords.TooMany)
                : await keeper.Base64Async(key, data, cancellationToken).ConfigureAwait(false);
            pictures.Add(PictureBodies.Of(kept));
        }

        return pictures;
    }

    /// <summary>The <c>content</c> array of a call's result: the response's <c>result</c>, or the response itself when it is the result.</summary>
    private static JsonElement? Content(JsonElement root)
    {
        JsonElement result = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object ? inner : root;
        return result.ValueKind == JsonValueKind.Object && result.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array
            ? content
            : null;
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
