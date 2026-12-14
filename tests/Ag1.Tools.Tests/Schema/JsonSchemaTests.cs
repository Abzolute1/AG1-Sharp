using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Tools.Schema;

namespace Ag1.Tools.Tests.Schema;

/// <summary>design spec P3.4 contract 6: tool arguments are validated against the tool's schema before anything else happens.</summary>
public sealed class JsonSchemaTests
{
    private const string Sample = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["name", "count"],
          "properties": {
            "name": { "type": "string", "minLength": 1, "maxLength": 5, "description": "ignored" },
            "count": { "type": "integer", "minimum": 1, "maximum": 10 },
            "mode": { "type": "string", "enum": ["fast", "slow"] },
            "flag": { "type": "boolean" },
            "items": { "type": "array", "minItems": 1, "maxItems": 2, "items": { "type": "object", "additionalProperties": false, "required": ["id"], "properties": { "id": { "type": "integer" } } } }
          }
        }
        """;

    private static readonly JsonSchema Schema = JsonSchema.Compile(Json(Sample));

    [Theory]
    [InlineData("""{"name":"ab","count":3}""")]
    [InlineData("""{"count":10,"name":"abcde","mode":"slow","flag":false,"items":[{"id":1},{"id":-2}]}""")]
    public void Arguments_that_conform_are_accepted(string json) => Assert.Null(Schema.Validate(Json(json)));

    [Theory]
    [InlineData("""[]""", "$: expected an object")]
    [InlineData("""{"name":"ab"}""", "$: 'count' is required")]
    [InlineData("""{"count":1}""", "$: 'name' is required")]
    [InlineData("""{"name":"ab","count":3,"extra":1}""", "$: 'extra' is not an argument of this tool; it takes name, count, mode, flag, items")]
    [InlineData("""{"name":"ab","name":"cd","count":3}""", "$: 'name' is given twice")]
    [InlineData("""{"name":7,"count":3}""", "$/name: expected a string")]
    [InlineData("""{"name":"","count":3}""", "$/name: expected at least 1 characters")]
    [InlineData("""{"name":"abcdef","count":3}""", "$/name: expected at most 5 characters")]
    [InlineData("""{"name":"ab","count":"3"}""", "$/count: expected an integer")]
    [InlineData("""{"name":"ab","count":1.5}""", "$/count: expected an integer")]
    [InlineData("""{"name":"ab","count":1e1}""", "$/count: expected an integer")]
    [InlineData("""{"name":"ab","count":0}""", "$/count: expected an integer from 1 to 10")]
    [InlineData("""{"name":"ab","count":11}""", "$/count: expected an integer from 1 to 10")]
    [InlineData("""{"name":"ab","count":3,"mode":"medium"}""", "$/mode: expected one of fast, slow")]
    [InlineData("""{"name":"ab","count":3,"flag":"yes"}""", "$/flag: expected true or false")]
    [InlineData("""{"name":"ab","count":3,"flag":null}""", "$/flag: expected true or false")]
    [InlineData("""{"name":"ab","count":3,"items":{}}""", "$/items: expected an array")]
    [InlineData("""{"name":"ab","count":3,"items":[]}""", "$/items: expected 1 to 2 items")]
    [InlineData("""{"name":"ab","count":3,"items":[{"id":1},{"id":2},{"id":3}]}""", "$/items: expected 1 to 2 items")]
    [InlineData("""{"name":"ab","count":3,"items":[{"id":1},{"id":"x"}]}""", "$/items/1/id: expected an integer")]
    [InlineData("""{"name":"ab","count":3,"items":[{"id":1,"more":2}]}""", "$/items/0: 'more' is not an argument of this tool; it takes id")]
    public void The_first_problem_is_reported_with_the_place_it_was_found(string json, string expected) =>
        Assert.Equal(expected, Schema.Validate(Json(json)));

    [Fact]
    public void An_unknown_argument_is_told_with_at_most_twenty_of_the_arguments_in_their_order_or_that_there_are_none()
    {
        string properties = string.Join(",", Enumerable.Range(1, 25).Select(static n => $"\"a{n}\":{{\"type\":\"boolean\"}}"));
        JsonSchema many = JsonSchema.Compile(Json("""{"type":"object","additionalProperties":false,"properties":{""" + properties + "}}"));
        JsonSchema none = JsonSchema.Compile(Json("""{"type":"object","additionalProperties":false}"""));

        Assert.Equal(
            "$: 'b' is not an argument of this tool; it takes " + string.Join(", ", Enumerable.Range(1, 20).Select(static n => "a" + n.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ", ...",
            many.Validate(Json("""{"b":true}""")));
        Assert.Equal("$: 'b' is not an argument of this tool; it takes none", none.Validate(Json("""{"b":true}""")));
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{}""")]
    [InlineData("""{"type":"number"}""")]
    [InlineData("""{"type":["string","null"]}""")]
    [InlineData("""{"type":"object"}""")]
    [InlineData("""{"type":"object","additionalProperties":true}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"required":["missing"]}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","pattern":"^a"}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"integer","minLength":1}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","minimum":1}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","enum":[]}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","enum":["x","x"]}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","enum":[1]}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"array"}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","items":{"type":"string"}}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","maxItems":1}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","minLength":-1}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","maxLength":1.5}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","properties":{}}}}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":[]}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"required":"a"}""")]
    [InlineData("""{"type":"object","additionalProperties":false,"oneOf":[]}""")]
    public void A_schema_that_says_something_this_validator_would_not_enforce_cannot_be_compiled(string schema)
    {
        ToolException error = Assert.Throws<ToolException>(() => JsonSchema.Compile(Json(schema)));

        Assert.Equal(ErrorCodes.ToolCatalogInvalid, error.Code);
    }

    [Fact]
    public void A_compiled_schema_names_its_properties()
    {
        Assert.Equal(["count", "flag", "items", "mode", "name"], Schema.PropertyNames.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Empty(JsonSchema.Compile(Json("""{"type":"string"}""")).PropertyNames);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = true });
        return document.RootElement.Clone();
    }
}
