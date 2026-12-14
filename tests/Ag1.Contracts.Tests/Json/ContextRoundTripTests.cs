using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Json;

namespace Ag1.Contracts.Tests.Json;

/// <summary>
/// Every type each source-generated JSON context of the contracts declares (the IPC bodies, the tool catalog, the model
/// contract and the journal's payloads) is read and written back through that context with every member present: a
/// document is made from the context's own metadata, read, written, read again and written again, and both writes give
/// the same bytes. A member the generator leaves out, renames or cannot read back fails here, in the contracts' own
/// suite, before any Host, tool host or client uses the type. Nothing is built by reflection: each value is made by the
/// context's own code, from its document.
/// </summary>
public sealed class ContextRoundTripTests
{
    private const string Hex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    public static TheoryData<string> Contexts => ["ipc", "tools", "model", "journal"];

    [Theory]
    [MemberData(nameof(Contexts))]
    public void Every_declared_type_is_read_and_written_back_to_the_same_bytes(string name)
    {
        JsonSerializerContext context = name switch
        {
            "ipc" => IpcJsonContext.Default,
            "tools" => ToolsJsonContext.Default,
            "model" => ModelJsonContext.Default,
            _ => JournalJsonContext.Default,
        };
        Type[] declared = [.. context.GetType().GetCustomAttributesData()
            .Where(static attribute => attribute.AttributeType == typeof(JsonSerializableAttribute))
            .Select(static attribute => (Type)attribute.ConstructorArguments[0].Value!)];
        Assert.NotEmpty(declared);

        var failures = new List<string>();
        foreach (Type type in declared)
        {
            try
            {
                JsonTypeInfo info = context.GetTypeInfo(type) ?? throw new InvalidOperationException("no type info");
                string document = Document(context, type, depth: 0);
                string written = JsonSerializer.Serialize(JsonSerializer.Deserialize(document, info), info);
                string again = JsonSerializer.Serialize(JsonSerializer.Deserialize(written, info), info);
                if (!string.Equals(written, again, StringComparison.Ordinal))
                {
                    failures.Add($"{type.Name}: {written} became {again}");
                }
            }
            catch (Exception failed) when (failed is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                failures.Add($"{type.Name}: {failed.GetType().Name}: {failed.Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>A JSON document of <paramref name="type"/> with every member present, made from the context's metadata.</summary>
    private static string Document(JsonSerializerContext context, Type type, int depth)
    {
        if (depth > 16)
        {
            throw new InvalidOperationException($"{type.Name} nests too deeply to make a document of");
        }

        JsonTypeInfo info = context.GetTypeInfo(type) ?? throw new InvalidOperationException($"the context has no type info for {type.Name}");
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Enumerable:
                return "[" + Document(context, info.ElementType!, depth + 1) + "]";
            case JsonTypeInfoKind.Dictionary:
                return "{" + Key(context, info.KeyType!) + ":" + Document(context, info.ElementType!, depth + 1) + "}";
            case JsonTypeInfoKind.Object when info.PolymorphismOptions is { DerivedTypes.Count: > 0 } polymorphism:
                {
                    JsonDerivedType derived = polymorphism.DerivedTypes[0];
                    string members = Members(context, context.GetTypeInfo(derived.DerivedType)!, depth);
                    string discriminator = JsonSerializer.Serialize(derived.TypeDiscriminator?.ToString() ?? string.Empty, context.GetTypeInfo(typeof(string))!);
                    return "{\"" + polymorphism.TypeDiscriminatorPropertyName + "\":" + discriminator + (members.Length > 0 ? "," + members : string.Empty) + "}";
                }

            case JsonTypeInfoKind.Object:
                return "{" + Members(context, info, depth) + "}";
            default:
                return Value(type, info);
        }
    }

    private static string Members(JsonSerializerContext context, JsonTypeInfo info, int depth) =>
        string.Join(',', info.Properties.Select(property => "\"" + property.Name + "\":" + Document(context, property.PropertyType, depth + 1)));

    private static string Key(JsonSerializerContext context, Type key)
    {
        string value = Value(key, context.GetTypeInfo(key));
        return value.StartsWith('"') ? value : "\"" + value + "\"";
    }

    /// <summary>The first sample of a value that the type's converter reads.</summary>
    private static string Value(Type type, JsonTypeInfo? info)
    {
        Type plain = Nullable.GetUnderlyingType(type) ?? type;
        foreach (string candidate in Candidates(plain))
        {
            try
            {
                if (info is null || JsonSerializer.Deserialize(candidate, info) is not null)
                {
                    return candidate;
                }
            }
            catch (JsonException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (ArgumentException)
            {
            }
        }

        throw new InvalidOperationException($"no sample of {plain.Name} is read by its converter");
    }

    private static IEnumerable<string> Candidates(Type type)
    {
        if (type.IsEnum)
        {
            string last = Enum.GetNames(type)[^1];
            yield return "\"" + last + "\"";
            yield return "\"" + char.ToLowerInvariant(last[0]) + last[1..] + "\"";
            yield return "\"" + Kebab(last) + "\"";
        }

        if (type.GetProperty("Prefix", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is string prefix)
        {
            yield return "\"" + prefix + "_" + new string('0', 31) + "1\"";
        }

        yield return "\"sample\"";
        yield return "1";
        yield return "true";
        yield return "1.5";
        yield return "\"sha256:" + Hex + "\"";
        yield return "\"" + Hex + "\"";
        yield return "\"2026-11-19T12:00:00.0000000Z\"";
        yield return "\"2026-11-19T12:00:00Z\"";
        yield return "\"AQI=\"";
        yield return """{"a":1}""";
    }

    private static string Kebab(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name)
        {
            if (char.IsUpper(c) && text.Length > 0)
            {
                text.Append('-');
            }

            text.Append(char.ToLowerInvariant(c));
        }

        return text.ToString();
    }
}
