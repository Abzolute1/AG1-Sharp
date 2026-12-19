using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The trusted side of a command's merged output. A secret can span chunks or cross the start of a
/// receipt's tail. Check the whole bounded stream before writing even a temporary blob. Verify the
/// original bytes against the wire receipt, then name only the safe bytes in the stored stream list.
/// </summary>
internal sealed class CommandOutput
{
    private const int Maximum = 8 * 1024 * 1024;
    private string? _clean;
    private BlobReference _safe;

    public BlobReference? Received { get; private set; }

    public async Task<(BlobReference Reference, bool Stored)> StoreAsync(Stream input, IBlobStore blobs)
    {
        using var buffer = new MemoryStream();
        byte[] part = new byte[ToolOutputChunk.MaxBytes];
        int count;
        while ((count = await input.ReadAsync(part, CancellationToken.None).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > Maximum)
            {
                throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The command exceeded the output stream limit.");
            }

            await buffer.WriteAsync(part.AsMemory(0, count), CancellationToken.None).ConfigureAwait(false);
        }

        ReadOnlyMemory<byte> raw = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        Received = new BlobReference(Sha256Digest.Compute(raw.Span), raw.Length);
        Encoding encoding = OutputText.Of(raw.Span, out int preamble);
        string text = encoding.GetString(raw.Span[preamble..]);
        string clean = Protect(text);
        ReadOnlyMemory<byte> bytes = raw;
        if (!string.Equals(text, clean, StringComparison.Ordinal))
        {
            _clean = clean;
            bytes = Encoding.UTF8.GetBytes(clean);
        }

        _safe = _clean is null ? Received.Value : new BlobReference(Sha256Digest.Compute(bytes.Span), bytes.Length);
        try
        {
            return (await ReceiptStore.StoreAsync(blobs, bytes).ConfigureAwait(false), true);
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException or Ag1Exception)
        {
            return (_safe, false);
        }
    }

    private static string Protect(string text)
    {
        string safe = Redactor.Shared.Redact(text);
        if (safe.Contains('\u001b', StringComparison.Ordinal))
        {
            // ANSI colour changes inside a key can hide its shape from the first pass.
            string plain = OutputText.Clean(safe);
            string checkedText = Redactor.Shared.Redact(plain);
            if (!string.Equals(plain, checkedText, StringComparison.Ordinal))
            {
                return checkedText;
            }
        }

        return safe;
    }

    /// <summary>
    /// Preserve the original process metrics. Verification requiring an exact copy must not certify
    /// results using a modified log. The stream summary describes the copy a reader can retrieve.
    /// </summary>
    public ToolReceipt ForStorage(ToolReceipt receipt)
    {
        if (Received is null && receipt.Tool is not ("shell" or "job" or "repo" or "check"))
        {
            return receipt;
        }

        ToolReceipt safe = receipt;
        if (_clean is not null)
        {
            safe = safe with
            {
                Streams = [.. receipt.Streams.Select(stream => string.Equals(stream.Name, ToolStreams.Output, StringComparison.Ordinal)
                    ? new StreamSummary(stream.Name, _safe.Size, _safe.Digest) : stream)],
            };
        }

        if (receipt.Error is { } error && Protect(error.Message) is { } message && !string.Equals(message, error.Message, StringComparison.Ordinal))
        {
            safe = safe with { Error = error with { Message = message } };
        }

        return receipt.Data.ValueKind == JsonValueKind.Object && CleanData(receipt.Data) is { } data ? safe with { Data = data } : safe;
    }

    private JsonElement? CleanData(JsonElement data)
    {
        using var buffer = new MemoryStream();
        bool changed = false;
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in data.EnumerateObject())
            {
                if (member.Value.ValueKind == JsonValueKind.String && member.Name is "head" or "tail" or "note")
                {
                    string original = member.Value.GetString()!;
                    string clean = Protect(original);
                    if (_clean is not null && member.Name is "head" or "tail")
                    {
                        // A clipped preview may start or end in the middle of a secret.
                        clean = _clean.Length <= 64 * 1024 ? _clean : member.NameEquals("head") ? _clean[..32_768] : _clean[^32_768..];
                    }

                    changed |= !string.Equals(original, clean, StringComparison.Ordinal);
                    writer.WriteString(member.Name, clean);
                }
                else
                {
                    member.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        if (!changed)
        {
            return null;
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }
}
