using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Tools.Catalog;
using Ag1.Tools.Schema;

namespace Ag1.Tools.Tests.Schema;

/// <summary>
/// A number or a boolean written as a string (dev run of 2026-12-10: <c>"start":"91"</c> in source_context was refused) is taken where
/// the tool's schema declares an integer or a boolean, at any depth, when the string spells exactly one value; anything else is left for
/// the schema to refuse in its own words, and a call that conforms is never rewritten.
/// </summary>
public sealed class SchemaCoercionTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Fact]
    public void The_refused_call_of_the_run_is_taken_with_its_numbers()
    {
        Assert.Equal(
            """{"excerpts":[{"end":211,"path":"SPEC.md","start":91}],"maxChars":14000}""",
            Prepared("source_context", """{"excerpts":[{"path":"SPEC.md","start":"91","end":"211"}],"maxChars":14000}"""));
    }

    [Theory]
    [InlineData("\"5000\"", "5000")]
    [InlineData("\" 5000 \"", "5000")]
    [InlineData("\"05000\"", "5000")]
    public void An_integer_written_as_a_string_is_taken(string given, string taken) =>
        Assert.Equal(
            """{"excerpts":[{"end":3,"path":"a.cs","start":1}],"maxChars":""" + taken + "}",
            Prepared("source_context", """{"excerpts":[{"path":"a.cs","start":1,"end":3}],"maxChars":""" + given + "}"));

    [Theory]
    [InlineData("\"true\"", "true")]
    [InlineData("\"TRUE\"", "true")]
    [InlineData("\"False\"", "false")]
    public void A_boolean_written_as_a_string_is_taken(string given, string taken) =>
        Assert.Equal(
            """{"ignoreCase":""" + taken + ""","pattern":"x"}""",
            Prepared("grep", """{"pattern":"x","ignoreCase":""" + given + "}"));

    [Theory]
    [InlineData("""{"excerpts":[{"path":"a","start":"1.0","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"1e2","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"+1","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"1 2","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"ninety","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"99999999999999999999","end":3}]}""", "$/excerpts/0/start: expected an integer")]
    [InlineData("""{"excerpts":[{"path":"a","start":"0","end":3}]}""", "$/excerpts/0/start: expected an integer from 1 to")]
    [InlineData("""{"excerpts":[{"path":"a","start":1,"end":3}],"maxChars":"100"}""", "$/maxChars: expected an integer from 4000 to 24000")]
    [InlineData("""{"excerpts":[{"path":"a","start":1,"end":3}],"extra":"1"}""", "$: 'extra' is not an argument of this tool")]
    public void A_string_that_does_not_spell_one_value_in_range_is_refused_in_the_schema_s_words(string arguments, string problem)
    {
        Assert.False(Catalog.TryPrepare("source_context", Json(arguments), out _, out ToolFailure? failure));
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("grep", """{"pattern":"x","ignoreCase":"yes"}""", "$/ignoreCase: expected true or false")]
    [InlineData("grep", """{"pattern":"x","ignoreCase":"1"}""", "$/ignoreCase: expected true or false")]
    [InlineData("grep", """{"pattern":5}""", "$/pattern: expected a string")]
    public void A_boolean_place_takes_only_true_or_false_and_a_number_is_never_made_a_string(string tool, string arguments, string problem)
    {
        Assert.False(Catalog.TryPrepare(tool, Json(arguments), out _, out ToolFailure? failure));
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_string_place_keeps_a_string_that_spells_a_number_or_a_boolean()
    {
        Assert.Equal("""{"pattern":"91"}""", Prepared("grep", """{"pattern":"91"}"""));
        Assert.Equal("""{"pattern":"true"}""", Prepared("grep", """{"pattern":"true"}"""));
    }

    /// <summary>
    /// Every tool, many calls its schema accepts, drawn from the schema itself, with strings that spell numbers and booleans where strings
    /// go: nothing is coerced, so a call accepted before keeps its canonical arguments, its digest and its idempotency key.
    /// </summary>
    [Fact]
    public void No_call_that_conforms_to_any_tool_s_schema_is_rewritten()
    {
        var random = new Draws(20261210);
        int checkedCalls = 0;
        foreach (ToolCatalogEntry entry in Catalog.Entries)
        {
            JsonSchema schema = JsonSchema.Compile(entry.InputSchema);
            for (int draw = 0; draw < 200; draw++)
            {
                using JsonDocument call = JsonDocument.Parse(Draw(entry.InputSchema, random));
                Assert.Null(schema.Validate(call.RootElement));
                Assert.Null(schema.Coerce(call.RootElement));
                if (Catalog.TryPrepare(entry.Name, call.RootElement, out PreparedToolCall? prepared, out _) && !Rewritten(entry.Name))
                {
                    Assert.Equal(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(call.RootElement.GetRawText())), prepared.ArgsCanonical.ToArray());
                }

                checkedCalls++;
            }
        }

        Assert.True(checkedCalls >= 5000);
    }

    /// <summary>The tools whose own forgiveness may rewrite a drawn call (paths, todo statuses, mockup names), checked through the schema alone.</summary>
    private static bool Rewritten(string tool) => tool is "read" or "ls" or "grep" or "find" or "write" or "edit" or "web_download" or "todo" or "mockup" or "artifact";

    /// <summary>A JSON text the schema accepts, drawn at random.</summary>
    private static string Draw(JsonElement schema, Draws random)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(schema, writer, random);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void Write(JsonElement schema, Utf8JsonWriter writer, Draws random)
    {
        switch (schema.GetProperty("type").GetString())
        {
            case "object":
                writer.WriteStartObject();
                HashSet<string> required = schema.TryGetProperty("required", out JsonElement names) ? [.. names.EnumerateArray().Select(static name => name.GetString()!)] : [];
                if (schema.TryGetProperty("properties", out JsonElement properties))
                {
                    foreach (JsonProperty property in properties.EnumerateObject().Where(property => required.Contains(property.Name) || random.Next(2) == 0))
                    {
                        writer.WritePropertyName(property.Name);
                        Write(property.Value, writer, random);
                    }
                }

                writer.WriteEndObject();
                break;
            case "array":
                int least = schema.TryGetProperty("minItems", out JsonElement min) ? min.GetInt32() : 0;
                int most = Math.Min(schema.TryGetProperty("maxItems", out JsonElement max) ? max.GetInt32() : int.MaxValue, least + 3);
                writer.WriteStartArray();
                for (int count = random.Next(least, most + 1); count > 0; count--)
                {
                    Write(schema.GetProperty("items"), writer, random);
                }

                writer.WriteEndArray();
                break;
            case "integer":
                long low = schema.TryGetProperty("minimum", out JsonElement minimum) ? minimum.GetInt64() : -1000;
                long high = schema.TryGetProperty("maximum", out JsonElement maximum) ? maximum.GetInt64() : low + 100_000;
                writer.WriteNumberValue(random.NextInt64(low, high + 1));
                break;
            case "boolean":
                writer.WriteBooleanValue(random.Next(2) == 0);
                break;
            default:
                writer.WriteStringValue(Text(schema, random));
                break;
        }
    }

    /// <summary>A string the schema accepts: one of its enum, or text, often text that spells a number or a boolean.</summary>
    private static string Text(JsonElement schema, Draws random)
    {
        if (schema.TryGetProperty("enum", out JsonElement choices))
        {
            JsonElement[] all = [.. choices.EnumerateArray()];
            return all[random.Next(all.Length)].GetString()!;
        }

        int least = schema.TryGetProperty("minLength", out JsonElement min) ? min.GetInt32() : 0;
        int most = schema.TryGetProperty("maxLength", out JsonElement max) ? max.GetInt32() : 64;
        string text = random.Next(4) switch
        {
            0 => random.Next(1, 100_000).ToString(CultureInfo.InvariantCulture),
            1 => "true",
            2 => "False",
            _ => "a.txt",
        };
        text = text.PadRight(least, '1');
        return text.Length > most ? text[..most] : text;
    }

    private static string Prepared(string tool, string arguments)
    {
        Assert.True(Catalog.TryPrepare(tool, Json(arguments), out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);
        return Encoding.UTF8.GetString(call.ArgsCanonical.Span);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    /// <summary>A fixed sequence of draws (xorshift64), the same at every run.</summary>
    private sealed class Draws(ulong seed)
    {
        private ulong _state = seed;

        public int Next(int below) => (int)(Step() % (ulong)below);

        public int Next(int low, int below) => low + Next(below - low);

        public long NextInt64(long low, long below) => low + (long)(Step() % (ulong)(below - low));

        private ulong Step()
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return _state;
        }
    }
}
