using System.Security.Cryptography;
using System.Text.Json;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The pane's own keys inside any document it shows (P9.0b, plan revision 179): Esc in a frame of the board ends the frame's use, and
/// Ctrl+Shift+E in any page or frame gives the preview the whole window or the chat back, and Ctrl+Shift+P hides it. The browser runs <see cref="Script"/> in every
/// document and frame as it is created, before the page's own scripts, so its listener comes first and no handler of the page can stop it;
/// it reacts only to keys the user pressed (<c>isTrusted</c>) and tells the desktop through the console function it took before the page
/// ran, with a key made for this run that no page can read. The desktop takes such a line out of the console; nothing else is run.
/// </summary>
public static class PreviewKeys
{
    /// <summary>The word for Ctrl+Shift+E.</summary>
    public const string Wide = "wide";

    /// <summary>The word for Esc in a frame.</summary>
    public const string Escape = "escape";

    /// <summary>The word for Ctrl+Shift+P, which hides the preview (row D-P8-117).</summary>
    public const string Toggle = "preview";

    private const string Prefix = "ag1s-key ";

    private const string Template = """
        (() => {
          const say = console.debug.bind(console);
          const word = 'ag1s-key KEY ';
          const framed = window.top !== window;
          addEventListener('keydown', (e) => {
            if (!e.isTrusted) return;
            if (e.ctrlKey && e.shiftKey && !e.altKey && !e.metaKey && e.code === 'KeyE') {
              e.preventDefault();
              e.stopImmediatePropagation();
              say(word + 'wide');
            } else if (e.ctrlKey && e.shiftKey && !e.altKey && !e.metaKey && e.code === 'KeyP') {
              e.preventDefault();
              e.stopImmediatePropagation();
              say(word + 'preview');
            } else if (framed && e.key === 'Escape') {
              say(word + 'escape');
            }
          }, true);
        })();
        """;

    /// <summary>A key for one run of the browser: 32 hex digits.</summary>
    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The script for every document, with <paramref name="key"/> in it.</summary>
    public static string Script(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Template.Replace("KEY", key, StringComparison.Ordinal);
    }

    /// <summary>
    /// The word of a <c>Runtime.consoleAPICalled</c> event (<paramref name="json"/>) that is the script's with <paramref name="key"/>:
    /// <see cref="Wide"/> or <see cref="Escape"/>; null for any other line, which the console keeps.
    /// </summary>
    public static string? Of(string json, string key)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(key);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("type", out JsonElement type) || !string.Equals(type.GetString(), "debug", StringComparison.Ordinal)
            || !root.TryGetProperty("args", out JsonElement args) || args.ValueKind != JsonValueKind.Array || args.GetArrayLength() != 1
            || !args[0].TryGetProperty("value", out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string text = value.GetString()!;
        string head = Prefix + key + " ";
        return text.StartsWith(head, StringComparison.Ordinal) && text[head.Length..] is Wide or Escape or Toggle ? text[head.Length..] : null;
    }
}
