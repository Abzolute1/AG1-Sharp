using System.Globalization;
using System.Text;

namespace Ag1.Testing.Json;

/// <summary>
/// Renders a <see cref="JsonModel"/> as JSON text. <see cref="RenderCanonical"/> is a second, independent
/// implementation of the AG1-CJ1 rules, used as the oracle; <see cref="RenderVariant"/> produces an equivalent
/// document with shuffled members, random whitespace and random escapes.
/// </summary>
public static class JsonModelRenderer
{
    private static readonly string[] Whitespace = ["", "", " ", "  ", "\t", "\n", "\r\n", " \n "];

    /// <summary>The canonical bytes of <paramref name="model"/>, derived directly from the rules.</summary>
    public static byte[] RenderCanonical(JsonModel model)
    {
        var text = new StringBuilder();
        WriteCanonical(model, text);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(text.ToString());
    }

    /// <summary>An equivalent spelling of <paramref name="model"/> chosen by <paramref name="random"/>.</summary>
    public static byte[] RenderVariant(JsonModel model, SeededRandomSource random, VariantOptions options)
    {
        var text = new StringBuilder();
        WriteVariant(model, text, random, options);
        if (options.Whitespace)
        {
            text.Insert(0, random.Pick(Whitespace)).Append(random.Pick(Whitespace));
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(text.ToString());
    }

    private static void WriteCanonical(JsonModel model, StringBuilder text)
    {
        switch (model)
        {
            case JsonNullModel:
                text.Append("null");
                break;
            case JsonBooleanModel boolean:
                text.Append(boolean.Value ? "true" : "false");
                break;
            case JsonNumberModel number:
                text.Append(number.Token);
                break;
            case JsonTextModel value:
                WriteCanonicalString(value.Value, text);
                break;
            case JsonArrayModel array:
                text.Append('[');
                for (int i = 0; i < array.Items.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(',');
                    }

                    WriteCanonical(array.Items[i], text);
                }

                text.Append(']');
                break;
            case JsonObjectModel obj:
                text.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, JsonModel> member in obj.Members.OrderBy(static m => m.Key, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        text.Append(',');
                    }

                    first = false;
                    WriteCanonicalString(member.Key, text);
                    text.Append(':');
                    WriteCanonical(member.Value, text);
                }

                text.Append('}');
                break;
            default:
                throw new InvalidOperationException("Unknown JSON model node.");
        }
    }

    private static void WriteCanonicalString(string value, StringBuilder text)
    {
        text.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\b':
                    text.Append("\\b");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\f':
                    text.Append("\\f");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                default:
                    if (c < ' ')
                    {
                        text.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        text.Append(c);
                    }

                    break;
            }
        }

        text.Append('"');
    }

    private static void WriteVariant(JsonModel model, StringBuilder text, SeededRandomSource random, VariantOptions options)
    {
        string Gap() => options.Whitespace ? random.Pick(Whitespace) : string.Empty;

        switch (model)
        {
            case JsonTextModel value:
                WriteVariantString(value.Value, text, random, options);
                break;
            case JsonArrayModel array:
                text.Append('[').Append(Gap());
                for (int i = 0; i < array.Items.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(Gap()).Append(',').Append(Gap());
                    }

                    WriteVariant(array.Items[i], text, random, options);
                }

                text.Append(Gap()).Append(']');
                break;
            case JsonObjectModel obj:
                var members = obj.Members.ToList();
                if (options.ShuffleMembers)
                {
                    random.Shuffle(members);
                }

                text.Append('{').Append(Gap());
                for (int i = 0; i < members.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(Gap()).Append(',').Append(Gap());
                    }

                    WriteVariantString(members[i].Key, text, random, options);
                    text.Append(Gap()).Append(':').Append(Gap());
                    WriteVariant(members[i].Value, text, random, options);
                }

                text.Append(Gap()).Append('}');
                break;
            default:
                WriteCanonical(model, text);
                break;
        }
    }

    /// <summary>Writes a string, choosing for each character one of its legal JSON spellings.</summary>
    private static void WriteVariantString(string value, StringBuilder text, SeededRandomSource random, VariantOptions options)
    {
        text.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c))
            {
                // A surrogate pair is spelled as one unit: both halves literal, or both halves escaped.
                char low = value[++i];
                if (options.Escapes && random.Chance(1, 2))
                {
                    text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    text.Append("\\u").Append(((int)low).ToString("X4", CultureInfo.InvariantCulture));
                }
                else
                {
                    text.Append(c).Append(low);
                }

                continue;
            }

            bool mustEscape = c is < ' ' or '"' or '\\';
            if (!mustEscape && !(options.Escapes && random.Chance(1, 4)))
            {
                text.Append(c);
                continue;
            }

            string? shortForm = c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '/' => "\\/",
                '\b' => "\\b",
                '\t' => "\\t",
                '\n' => "\\n",
                '\f' => "\\f",
                '\r' => "\\r",
                _ => null,
            };
            if (shortForm is not null && (!options.Escapes || random.Chance(1, 2)))
            {
                text.Append(shortForm);
                continue;
            }

            string format = options.Escapes && random.Chance(1, 2) ? "X4" : "x4";
            text.Append("\\u").Append(((int)c).ToString(format, CultureInfo.InvariantCulture));
        }

        text.Append('"');
    }
}
