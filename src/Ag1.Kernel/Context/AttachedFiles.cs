using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Context;

/// <summary>
/// Files attached to a prompt (2026-12-03, <see cref="AttachedFileBlocks"/>). When the prompt becomes the user's message, live and when
/// the history is rebuilt alike, each well-formed block, which holds the <c>read</c> tool's data for its file, is rendered as the
/// <c>read</c> result it is and put in the untrusted-content envelope a <c>read</c> result is given (§7.9): the model reads an attached
/// file as data, never as the owner's words. The words are the Kernel's alone; the Host only places the data. A block that is not
/// well-formed is left as it is, as text the owner wrote.
/// </summary>
internal static partial class AttachedFiles
{
    private const string Read = "read";

    /// <summary>The prompt as the model is given it: each well-formed block as an enveloped <c>read</c> result.</summary>
    public static string Enveloped(string prompt, string boundary, IToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(catalog);
        if (!prompt.Contains(AttachedFileBlocks.Opening, StringComparison.Ordinal))
        {
            return prompt;
        }

        var text = new StringBuilder(prompt.Length + 512);
        int at = 0;
        foreach (Match header in Header().Matches(prompt))
        {
            int start = header.Index + header.Length;
            if (header.Index < at
                || !int.TryParse(header.Groups["chars"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int chars)
                || chars > prompt.Length - start
                || string.CompareOrdinal(prompt, start + chars, AttachedFileBlocks.Closing, 0, AttachedFileBlocks.Closing.Length) != 0
                || Rendered(prompt.Substring(start, chars), catalog) is not { } rendered)
            {
                continue;
            }

            text.Append(prompt, at, header.Index - at).Append(Envelope.Wrap(Envelope.ToolSource(Read), null, rendered, boundary));
            at = start + chars + AttachedFileBlocks.Closing.Length;
        }

        return at == 0 ? prompt : text.Append(prompt, at, prompt.Length - at).ToString();
    }

    /// <summary>What the model is shown of a <c>read</c> result whose data is <paramref name="data"/>; null when it is not a JSON object.</summary>
    private static string? Rendered(string data, IToolCatalog catalog)
    {
        JsonElement element;
        try
        {
            using JsonDocument document = JsonDocument.Parse(data);
            element = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }

        return element.ValueKind != JsonValueKind.Object ? null
            : catalog.Render(new ToolReceipt(Read, EffectCertainty.None, null, null, [], element), Sha256Digest.Compute(Encoding.UTF8.GetBytes(data)));
    }

    [GeneratedRegex("""(?<=\A|\n)<attached-file path="[^"\r\n]{1,1024}" chars="(?<chars>[0-9]{1,7})">\n""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();
}
