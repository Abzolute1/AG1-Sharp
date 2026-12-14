using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>
/// A generated tool-call arguments text from one seed (D-P8-65): a JSON object whose members are strings, numbers, literals and nested
/// objects and arrays (some holding the member read, which must not count), with the member read at most once at the top, its value
/// made of the characters that make reading hard (quotes, backslashes, line ends, controls, direction marks, surrogate pairs, long
/// runs), each written with plain or <c>\u</c> escapes, with or without white space between tokens; and a way to cut the text into
/// fragments. Also a text of JSON-like pieces in any order, which is mostly not JSON. FsCheck prints the seed of a failing case.
/// </summary>
/// <param name="Seed">The seed.</param>
public sealed record DraftCase(int Seed)
{
    private static readonly string[] ValuePieces =
    [
        "src/", "main.js", "C:\\work\\", "index.html", " ", "  ", "\n", "\r\n", "\t", "\"", "\\", "é", "😀", "\u202e", "\u0001", "/", "{", "}",
        "[", "]", ",", ":", "npm test", "a", "b", "x\u200f", "ü", "\u2066",
    ];

    private static readonly string[] Names = ["path", "command", "content", "description", "pathx", "Path", "p", "edits", "cwd"];

    private static readonly string[] Pieces =
    [
        "{", "}", "[", "]", ",", ":", "\"", "\\", "\\\"", "\\u", "\\u00", "\\u0041", "\\n", "\\x", "path", "\"path\"", "\"path\":", "\"a\"", " ", "\n",
        "1", "-2.5e3", "true", "null", "\u0001", "é", "😀", "\"command\":\"ls\\n", "{\"path\":\"a.txt\"}",
    ];

    /// <summary>The member read.</summary>
    public string Member => Seed % 3 == 0 ? "command" : "path";

    /// <summary>Whether the member's first line is enough.</summary>
    public bool FirstLine => Seed % 3 == 0;

    /// <summary>The member's value, or null when the object does not have it at its top.</summary>
    public string? Value
    {
        get
        {
            var random = new Xorshift(Seed);
            return random.Next(5) == 0 ? null : MakeValue(random);
        }
    }

    /// <summary>The whole arguments text, and where the member's closing quote is in it (-1 when it has none at the top).</summary>
    public (string Text, int Closing) Json()
    {
        var random = new Xorshift(Seed);
        string? value = random.Next(5) == 0 ? null : MakeValue(random);
        var text = new StringBuilder();
        Space(text, random);
        text.Append('{');
        int members = random.Next(6);
        int at = value is null ? -1 : random.Next(members + 1);
        int closing = -1;
        for (int index = 0; index <= members; index++)
        {
            if (index > 0)
            {
                Space(text, random);
                text.Append(',');
            }

            Space(text, random);
            if (index == at)
            {
                Write(text, Member, random);
                Space(text, random);
                text.Append(':');
                Space(text, random);
                Write(text, value!, random);
                closing = text.Length - 1;
                continue;
            }

            string name = Names[random.Next(Names.Length)];
            Write(text, string.Equals(name, Member, StringComparison.Ordinal) ? name + "_" : name, random);
            Space(text, random);
            text.Append(':');
            Space(text, random);
            Other(text, random, depth: 0);
        }

        Space(text, random);
        text.Append('}');
        return (text.ToString(), closing);
    }

    /// <summary>JSON-like pieces in any order: mostly not JSON, now and then a start of it.</summary>
    public string Noise
    {
        get
        {
            var random = new Xorshift(Seed ^ 0x2545f491);
            int count = random.Next(60);
            return string.Concat(Enumerable.Range(0, count).Select(_ => Pieces[random.Next(Pieces.Length)]));
        }
    }

    /// <summary><paramref name="text"/> cut into fragments of 1 to 9 characters, or the whole of it now and then.</summary>
    public IReadOnlyList<string> Cut(string text)
    {
        var random = new Xorshift(Seed ^ 0x5bd1e995);
        var fragments = new List<string>();
        int at = 0;
        while (at < text.Length)
        {
            int length = Math.Min(text.Length - at, random.Next(12) == 0 ? text.Length : 1 + random.Next(9));
            fragments.Add(text.Substring(at, length));
            at += length;
        }

        return fragments;
    }

    private static string MakeValue(Xorshift random)
    {
        var value = new StringBuilder();
        int pieces = random.Next(8) == 0 ? 200 + random.Next(200) : random.Next(12);
        for (int index = 0; index < pieces; index++)
        {
            value.Append(ValuePieces[random.Next(ValuePieces.Length)]);
        }

        return value.ToString();
    }

    private static void Space(StringBuilder text, Xorshift random)
    {
        switch (random.Next(6))
        {
            case 0:
                text.Append(' ');
                break;
            case 1:
                text.Append("\n  ");
                break;
        }
    }

    /// <summary>Writes a JSON string: each character plain where JSON allows it, or as a <c>\u</c> escape, or with its short escape.</summary>
    private static void Write(StringBuilder text, string value, Xorshift random)
    {
        bool escapeAll = random.Next(4) == 0;
        text.Append('"');
        foreach (char one in value)
        {
            string? shortEscape = one switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => null,
            };
            if (escapeAll || (one < ' ' && shortEscape is null) || (shortEscape is not null && random.Next(3) == 0) || (char.IsSurrogate(one) && random.Next(2) == 0))
            {
                text.Append("\\u").Append(((int)one).ToString(random.Next(2) == 0 ? "x4" : "X4", CultureInfo.InvariantCulture));
            }
            else if (shortEscape is not null)
            {
                text.Append(shortEscape);
            }
            else if (one == '/' && random.Next(3) == 0)
            {
                text.Append("\\/");
            }
            else
            {
                text.Append(one);
            }
        }

        text.Append('"');
    }

    /// <summary>Another member's value: a string (now and then the member read, in words), a number, a literal, an object or an array.</summary>
    private void Other(StringBuilder text, Xorshift random, int depth)
    {
        switch (depth > 3 ? random.Next(3) : random.Next(5))
        {
            case 0:
                Write(text, random.Next(3) == 0 ? "\"" + Member + "\": \"no\"" : MakeValue(random), random);
                break;
            case 1:
                text.Append(random.Next(2) == 0 ? "-12.5e-3" : "42");
                break;
            case 2:
                text.Append(random.Next(3) switch { 0 => "true", 1 => "false", _ => "null" });
                break;
            case 3:
                text.Append('{');
                Space(text, random);
                Write(text, Member, random);
                text.Append(':');
                Other(text, random, depth + 1);
                text.Append(',');
                Write(text, "k", random);
                text.Append(':');
                Other(text, random, depth + 1);
                text.Append('}');
                break;
            default:
                text.Append('[');
                Other(text, random, depth + 1);
                text.Append(',');
                Space(text, random);
                Other(text, random, depth + 1);
                text.Append(']');
                break;
        }
    }

    /// <summary>A small generator of the test's own, the platform's being banned for determinism (§10.3).</summary>
    private sealed class Xorshift(int seed)
    {
        private uint _state = (uint)seed | 1;

        public int Next(int bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)(_state % (uint)bound);
        }
    }
}
