using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Domain.Errors;

namespace Ag1.Tools.Data;

/// <summary>Reads the typed arguments of a tool and writes its typed result.</summary>
public static class ToolJson
{
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement.Clone();

    /// <summary>An empty JSON object: the result data of a tool that has nothing to add to its receipt.</summary>
    public static JsonElement EmptyObject => Empty;

    /// <summary>Reads arguments of type <typeparamref name="T"/> from their canonical bytes.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolArgumentsInvalid"/>: the bytes are not arguments of that tool.</exception>
    public static T ReadArguments<T>(ReadOnlySpan<byte> canonicalArguments)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(canonicalArguments, TypeInfo<T>())
                ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "The arguments are null.");
        }
        catch (JsonException error)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "The arguments do not match the tool's schema.", error);
        }
    }

    /// <summary>The JSON object for result data of type <typeparamref name="T"/>.</summary>
    public static JsonElement WriteData<T>(T data)
        where T : class =>
        JsonSerializer.SerializeToElement(data, TypeInfo<T>());

    /// <summary>Reads result data of type <typeparamref name="T"/>; null when the object is not of that shape.</summary>
    public static T? ReadData<T>(JsonElement data)
        where T : class
    {
        try
        {
            return data.Deserialize(TypeInfo<T>());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonTypeInfo<T> TypeInfo<T>() =>
        ToolDataJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
        ?? throw new NotSupportedException($"{typeof(T).Name} is not a tool argument or result type.");
}
