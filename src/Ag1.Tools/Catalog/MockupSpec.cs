using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Preview;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>mockup</c> tool (the owner's request of 2026-12-10, "a first class polished mockup function"): one call puts a mockup the model
/// drew beside the conversation, on the session's mockup board in the desktop's preview, for the owner to approve or ask to change. The
/// Host keeps every version outside the workspace, so nothing is written into the project; it runs at every level, and what it shows is
/// the model's own content, so it taints nothing. Offered exactly when <c>preview</c> is.
/// </summary>
internal sealed class MockupSpec : ToolSpec
{
    private const string Description =
        "Show a mockup for the user to approve or change. One call per mockup; html "
        + "is a fragment, page or <svg>, self-contained (inline CSS/JS, no network). Bare HTML is styled; CSS vars --bg --surface --text "
        + "--muted --accent --accent-text --border --radius --font --mono. Other names show side by side; the same name revises. "
        + "sendPrompt('text') fills the user's message box. Then stop; the user chooses.";

    // The bounds of the name, the size and the HTML are checked in Check and by the Host, in words the model can act on, rather than spelt
    // out here: every character of the schema is carried in the head of every request (the preview tools' allowance in HeadCeilingTests).
    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["name", "html"],
          "properties": {
            "name": { "type": "string" },
            "html": { "type": "string" },
            "title": { "type": "string" },
            "width": { "type": "integer" },
            "height": { "type": "integer" }
          }
        }
        """;

    /// <summary>The base letters of U+00C0 to U+00FF, one character each; see <see cref="Folded"/>.</summary>
    private const string Latin1 = "aaaaaa1ceeeeiiiidnooooo-ouuuuy23" + "aaaaaa1ceeeeiiiidnooooo-ouuuuy2y";

    /// <summary>The base letters of U+0100 to U+017F, one character each; see <see cref="Folded"/>.</summary>
    private const string LatinExtendedA =
        "aaaaaaccccccccddddeeeeeeeeeegggggggghhhhiiiiiiiiii44jjkkkllllllllllnnnnnnnnnoooooo55"
        + "rrrrrrssssssssttttttuuuuuuuuuuuuwwyyyzzzzzzs";

    public MockupSpec()
        : base(Describe(ToolNames.Mockup, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.SmallResultBytes, EveryWorkingPhase, ["name"]))
    {
    }

    /// <inheritdoc />
    public override bool PlainFailures => true;

    /// <summary>
    /// A name that breaks the rule becomes its slug (2026-12-10: a local model's first mockups were "Settings — compact" and "Settings —
    /// spacious"), since the description has no room to spell the rule out: accents dropped, lower case, each run of other characters one
    /// hyphen, none at either end, cut to <see cref="MockupLimits.LongestName"/>. A call without a title is given the name as written as its
    /// title, so the words the model chose are kept. A name that obeys the rule is never touched, so a call accepted before keeps its
    /// arguments, digest and idempotency key; a name with no Latin letter or digit has no slug and is left to be refused. Two names that
    /// differ only in what the slug drops ("Settings — compact" and "settings compact") are one mockup, the later a revision: intended.
    /// </summary>
    public override JsonDocument? Normalize(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || Text(arguments, "name") is not { } name || MockupLimits.IsName(name) || Slug(name) is not { } slug)
        {
            return null;
        }

        bool titled = arguments.TryGetProperty("title", out _);
        string title = Cut(name.Trim(), MockupLimits.LongestTitle);
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in arguments.EnumerateObject())
            {
                if (string.Equals(member.Name, "name", StringComparison.Ordinal))
                {
                    writer.WriteString("name", slug);
                }
                else
                {
                    member.WriteTo(writer);
                }
            }

            if (!titled && title.Length > 0)
            {
                writer.WriteString("title", title);
            }

            writer.WriteEndObject();
        }

        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    /// <summary>
    /// The slug of <paramref name="name"/>, a name that obeys <see cref="MockupLimits.IsName"/>; null when nothing of it is left. The
    /// build runs with invariant globalization, where <see cref="string.Normalize()"/> decomposes nothing, so the accented Latin letters
    /// (Latin-1 and Latin Extended-A) are folded by <see cref="Folded"/>, and combining marks a name already carries are dropped.
    /// </summary>
    internal static string? Slug(string name)
    {
        var slug = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            char lower = char.ToLowerInvariant(c);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                slug.Append(lower);
            }
            else if (Folded(c) is { } letters)
            {
                slug.Append(letters);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        string cut = slug.ToString(0, Math.Min(slug.Length, MockupLimits.LongestName)).Trim('-');
        return cut.Length > 0 && MockupLimits.IsName(cut) ? cut : null;
    }

    /// <summary>
    /// The base letters of an accented Latin letter, U+00C0 to U+017F (é is e, ß is ss, Œ is oe); null for any other character, and
    /// for × and ÷. One character of <see cref="Latin1"/> or <see cref="LatinExtendedA"/> per code point; a digit stands for two letters.
    /// </summary>
    private static string? Folded(char c)
    {
        char letter = c switch
        {
            >= '\u00C0' and <= '\u00FF' => Latin1[c - '\u00C0'],
            >= '\u0100' and <= '\u017F' => LatinExtendedA[c - '\u0100'],
            _ => '-',
        };
        return letter switch
        {
            '-' => null,
            '1' => "ae",
            '2' => "th",
            '3' => "ss",
            '4' => "ij",
            '5' => "oe",
            _ => letter.ToString(),
        };
    }

    /// <summary><paramref name="text"/> cut to <paramref name="most"/> characters, never between the two halves of a surrogate pair.</summary>
    private static string Cut(string text, int most) =>
        text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];

    /// <inheritdoc />
    public override string? Check(JsonElement arguments)
    {
        string name = Text(arguments, "name")!;
        string html = Text(arguments, "html")!;
        if (!MockupLimits.IsName(name))
        {
            return "$/name: a mockup's name is 1 to 40 characters of a-z, 0-9 and -, such as home or pricing-b";
        }

        if (Number(arguments, "width") is { } width && !MockupLimits.IsSide(width) || Number(arguments, "height") is { } height && !MockupLimits.IsSide(height))
        {
            return "$/width: a mockup's width and height are 120 to 8000 CSS pixels; leave height out to fit a fragment's content";
        }

        int bytes = Encoding.UTF8.GetByteCount(html);
        return string.IsNullOrWhiteSpace(html) ? "$/html: give the mockup's HTML or SVG"
            : bytes > MockupLimits.MostBytes
                ? string.Create(CultureInfo.InvariantCulture, $"$/html: a mockup is at most 1 MiB and this one is {bytes / 1024} KiB; draw it with less, or split it into several mockups")
                : null;
    }

    /// <inheritdoc />
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
    [
        new("Mockup", Text(arguments, "name") ?? string.Empty),
        .. Text(arguments, "title") is { } title ? [new ApprovalField("Title", title)] : Array.Empty<ApprovalField>(),
        new("Content", Text(arguments, "html") ?? string.Empty),
    ];

    /// <inheritdoc />
    public override string Render(ToolReceipt receipt) => McpCallSpec.TextOf(receipt);

    private static int? Number(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : null;
}
