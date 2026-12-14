using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Tools.Schema;

/// <summary>
/// The part of JSON Schema that tool arguments are written in, compiled once and applied to every call
/// (design spec P3.4 contract 6). A schema that uses a keyword this type does not enforce cannot be compiled,
/// so nothing a tool's schema says is ever silently ignored. Objects are closed: a member the schema does not
/// name is an error.
/// </summary>
public sealed class JsonSchema
{
    private static readonly FrozenSet<string> Keywords = FrozenSet.ToFrozenSet(
        ["type", "description", "properties", "required", "additionalProperties", "enum", "minimum", "maximum", "minLength", "maxLength", "items", "minItems", "maxItems"],
        StringComparer.Ordinal);

    /// <summary>The most argument names an unknown argument's refusal lists.</summary>
    private const int ShownNames = 20;

    private readonly SchemaKind _kind;
    private readonly FrozenDictionary<string, JsonSchema> _properties;
    private readonly string _names;
    private readonly FrozenSet<string> _required;
    private readonly FrozenSet<string>? _enum;
    private readonly JsonSchema? _items;
    private readonly long? _minimum;
    private readonly long? _maximum;
    private readonly int? _minLength;
    private readonly int? _maxLength;
    private readonly int? _minItems;
    private readonly int? _maxItems;

    private JsonSchema(JsonElement schema, string where)
    {
        Require(schema.ValueKind == JsonValueKind.Object, where, "a schema is an object");
        foreach (JsonProperty member in schema.EnumerateObject())
        {
            Require(Keywords.Contains(member.Name), where, $"the keyword '{member.Name}' is not supported");
        }

        _kind = ReadKind(schema, where);
        _properties = ReadProperties(schema, where);
        _names = Names(schema);
        _required = ReadNames(schema, "required", where);
        _enum = schema.TryGetProperty("enum", out _) ? ReadNames(schema, "enum", where) : null;
        _items = schema.TryGetProperty("items", out JsonElement items) ? new JsonSchema(items, where + "/items") : null;
        _minimum = ReadInteger(schema, "minimum", where);
        _maximum = ReadInteger(schema, "maximum", where);
        _minLength = (int?)ReadInteger(schema, "minLength", where);
        _maxLength = (int?)ReadInteger(schema, "maxLength", where);
        _minItems = (int?)ReadInteger(schema, "minItems", where);
        _maxItems = (int?)ReadInteger(schema, "maxItems", where);
        RequireConsistent(schema, where);
    }

    /// <summary>The names of the members an object schema allows, in no particular order.</summary>
    public IReadOnlyCollection<string> PropertyNames => _properties.Keys;

    /// <summary>Compiles <paramref name="schema"/>.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolCatalogInvalid"/>: the schema uses something this type does not enforce.</exception>
    public static JsonSchema Compile(JsonElement schema) => new(schema, "$");

    /// <summary>Checks <paramref name="instance"/>. Returns null when it conforms, and otherwise the first problem with the place it was found.</summary>
    public string? Validate(JsonElement instance) => Validate(instance, "$");

    /// <summary>
    /// <paramref name="instance"/> with each string that stands where this schema declares an integer or a boolean replaced by the value it
    /// spells exactly (2026-12-10: a local model sent <c>"start":"91"</c>); null when there is none, so a call that conforms is never
    /// rewritten. An integer is an optional minus and ASCII digits within Int64, spaces around it trimmed; a boolean is true or false in
    /// any case. Only what this type models is walked: declared properties and the items of arrays. A member the schema does not declare,
    /// a string-typed place and any other text are left as they came, for <see cref="Validate(JsonElement)"/> to refuse in its own words.
    /// This schema language has no number type, no type list and no oneOf or anyOf, so no place here can take a string as well.
    /// </summary>
    public JsonDocument? Coerce(JsonElement instance)
    {
        if (!Coerces(instance))
        {
            return null;
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(instance, writer);
        }

        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    /// <summary>Whether a string somewhere in <paramref name="instance"/> spells the integer or boolean this schema declares there.</summary>
    private bool Coerces(JsonElement instance) => _kind switch
    {
        SchemaKind.Object => instance.ValueKind == JsonValueKind.Object && instance.EnumerateObject().Any(member => _properties.TryGetValue(member.Name, out JsonSchema? schema) && schema.Coerces(member.Value)),
        SchemaKind.Array => instance.ValueKind == JsonValueKind.Array && instance.EnumerateArray().Any(_items!.Coerces),
        SchemaKind.Integer => SpelledInteger(instance) is not null,
        SchemaKind.Boolean => SpelledBoolean(instance) is not null,
        _ => false,
    };

    private void Write(JsonElement instance, Utf8JsonWriter writer)
    {
        switch (_kind)
        {
            case SchemaKind.Object when instance.ValueKind == JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty member in instance.EnumerateObject())
                {
                    writer.WritePropertyName(member.Name);
                    if (_properties.TryGetValue(member.Name, out JsonSchema? schema))
                    {
                        schema.Write(member.Value, writer);
                    }
                    else
                    {
                        member.Value.WriteTo(writer);
                    }
                }

                writer.WriteEndObject();
                break;
            case SchemaKind.Array when instance.ValueKind == JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in instance.EnumerateArray())
                {
                    _items!.Write(item, writer);
                }

                writer.WriteEndArray();
                break;
            case SchemaKind.Integer when SpelledInteger(instance) is { } number:
                writer.WriteNumberValue(number);
                break;
            case SchemaKind.Boolean when SpelledBoolean(instance) is { } flag:
                writer.WriteBooleanValue(flag);
                break;
            default:
                instance.WriteTo(writer);
                break;
        }
    }

    /// <summary>The integer a string spells exactly: an optional minus and digits, spaces around it trimmed, within Int64; else null.</summary>
    private static long? SpelledInteger(JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string text = instance.GetString()!.Trim(' ', '\t', '\r', '\n');
        int digits = text.StartsWith('-') ? 1 : 0;
        return text.Length > digits && text.AsSpan(digits).ContainsAnyExceptInRange('0', '9') is false
            && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            ? number
            : null;
    }

    /// <summary>The boolean a string spells: true or false in any case, spaces around it trimmed; else null.</summary>
    private static bool? SpelledBoolean(JsonElement instance) =>
        instance.ValueKind != JsonValueKind.String ? null
        : instance.GetString()!.Trim(' ', '\t', '\r', '\n') switch
        {
            var text when string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) => true,
            var text when string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) => false,
            _ => null,
        };

    private static void Require(bool condition, string where, string problem)
    {
        if (!condition)
        {
            throw new ToolException(ErrorCodes.ToolCatalogInvalid, $"The schema at {where} is not usable: {problem}.");
        }
    }

    private static SchemaKind ReadKind(JsonElement schema, string where)
    {
        string? name = schema.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null;
        SchemaKind kind = name switch
        {
            "object" => SchemaKind.Object,
            "string" => SchemaKind.String,
            "integer" => SchemaKind.Integer,
            "boolean" => SchemaKind.Boolean,
            "array" => SchemaKind.Array,
            _ => SchemaKind.None,
        };
        Require(kind != SchemaKind.None, where, "'type' must be object, string, integer, boolean or array");
        return kind;
    }

    /// <summary>
    /// What an unknown argument's refusal adds (2026-12-10): the arguments the object takes, in the order the schema declares them,
    /// at most <see cref="ShownNames"/>; empty when it takes none.
    /// </summary>
    private static string Names(JsonElement schema)
    {
        string[] names = schema.TryGetProperty("properties", out JsonElement declared) && declared.ValueKind == JsonValueKind.Object
            ? [.. declared.EnumerateObject().Select(static property => property.Name)]
            : [];
        return names.Length == 0
            ? "; it takes none"
            : "; it takes " + string.Join(", ", names.Take(ShownNames)) + (names.Length > ShownNames ? ", ..." : string.Empty);
    }

    private static FrozenDictionary<string, JsonSchema> ReadProperties(JsonElement schema, string where)
    {
        var properties = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        if (schema.TryGetProperty("properties", out JsonElement declared))
        {
            Require(declared.ValueKind == JsonValueKind.Object, where, "'properties' is an object");
            foreach (JsonProperty property in declared.EnumerateObject())
            {
                properties.Add(property.Name, new JsonSchema(property.Value, where + "/" + property.Name));
            }
        }

        return properties.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenSet<string> ReadNames(JsonElement schema, string keyword, string where)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (schema.TryGetProperty(keyword, out JsonElement list))
        {
            Require(list.ValueKind == JsonValueKind.Array, where, $"'{keyword}' is an array of strings");
            foreach (JsonElement item in list.EnumerateArray())
            {
                Require(item.ValueKind == JsonValueKind.String && names.Add(item.GetString()!), where, $"'{keyword}' is an array of distinct strings");
            }
        }

        return names.ToFrozenSet(StringComparer.Ordinal);
    }

    private static long? ReadInteger(JsonElement schema, string keyword, string where)
    {
        if (!schema.TryGetProperty(keyword, out JsonElement value))
        {
            return null;
        }

        Require(value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _), where, $"'{keyword}' is an integer");
        return value.GetInt64();
    }

    /// <summary>Each keyword belongs to one type; a keyword on another type would never be applied, so it is refused.</summary>
    private void RequireConsistent(JsonElement schema, string where)
    {
        bool closed = schema.TryGetProperty("additionalProperties", out JsonElement additional) && additional.ValueKind == JsonValueKind.False;
        Require(_kind != SchemaKind.Object || closed, where, "an object must say \"additionalProperties\": false");
        bool objectKeyword = schema.TryGetProperty("properties", out _) || schema.TryGetProperty("required", out _) || schema.TryGetProperty("additionalProperties", out _);
        Require(_kind == SchemaKind.Object || !objectKeyword, where, "only an object has properties");
        Require(_required.All(_properties.ContainsKey), where, "every required member is a declared property");
        Require(_kind == SchemaKind.String || (_enum is null && _minLength is null && _maxLength is null), where, "only a string has enum, minLength and maxLength");
        Require(_enum is not { Count: 0 }, where, "'enum' lists at least one value");
        Require(_kind == SchemaKind.Integer || (_minimum is null && _maximum is null), where, "only an integer has minimum and maximum");
        Require((_kind == SchemaKind.Array) == (_items is not null), where, "an array, and only an array, has items");
        Require(_kind == SchemaKind.Array || (_minItems is null && _maxItems is null), where, "only an array has minItems and maxItems");
        Require(_minLength is null or >= 0 && _maxLength is null or >= 0 && _minItems is null or >= 0 && _maxItems is null or >= 0, where, "a length is not negative");
    }

    private string? Validate(JsonElement instance, string where) => _kind switch
    {
        SchemaKind.Object => ValidateObject(instance, where),
        SchemaKind.String => ValidateString(instance, where),
        SchemaKind.Integer => ValidateInteger(instance, where),
        SchemaKind.Boolean => instance.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : $"{where}: expected true or false",
        _ => ValidateArray(instance, where),
    };

    private string? ValidateObject(JsonElement instance, string where)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return $"{where}: expected an object";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty member in instance.EnumerateObject())
        {
            if (!_properties.TryGetValue(member.Name, out JsonSchema? schema))
            {
                return $"{where}: '{member.Name}' is not an argument of this tool{_names}";
            }

            if (!seen.Add(member.Name))
            {
                return $"{where}: '{member.Name}' is given twice";
            }

            if (schema.Validate(member.Value, where + "/" + member.Name) is { } problem)
            {
                return problem;
            }
        }

        string? missing = _required.Order(StringComparer.Ordinal).FirstOrDefault(name => !seen.Contains(name));
        return missing is null ? null : $"{where}: '{missing}' is required";
    }

    private string? ValidateString(JsonElement instance, string where)
    {
        if (instance.ValueKind != JsonValueKind.String)
        {
            return $"{where}: expected a string";
        }

        string text = instance.GetString()!;
        if (_enum is not null && !_enum.Contains(text))
        {
            return $"{where}: expected one of {string.Join(", ", _enum.Order(StringComparer.Ordinal))}";
        }

        if (text.Length < (_minLength ?? 0))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{where}: expected at least {_minLength} characters");
        }

        return text.Length > (_maxLength ?? int.MaxValue)
            ? string.Create(CultureInfo.InvariantCulture, $"{where}: expected at most {_maxLength} characters")
            : null;
    }

    private string? ValidateInteger(JsonElement instance, string where)
    {
        if (instance.ValueKind != JsonValueKind.Number || !instance.TryGetInt64(out long value))
        {
            return $"{where}: expected an integer";
        }

        return value < (_minimum ?? long.MinValue) || value > (_maximum ?? long.MaxValue)
            ? string.Create(CultureInfo.InvariantCulture, $"{where}: expected an integer from {_minimum ?? long.MinValue} to {_maximum ?? long.MaxValue}")
            : null;
    }

    private string? ValidateArray(JsonElement instance, string where)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            return $"{where}: expected an array";
        }

        int count = instance.GetArrayLength();
        if (count < (_minItems ?? 0) || count > (_maxItems ?? int.MaxValue))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{where}: expected {_minItems ?? 0} to {_maxItems ?? int.MaxValue} items");
        }

        int index = 0;
        foreach (JsonElement item in instance.EnumerateArray())
        {
            if (_items!.Validate(item, string.Create(CultureInfo.InvariantCulture, $"{where}/{index}")) is { } problem)
            {
                return problem;
            }

            index++;
        }

        return null;
    }
}
