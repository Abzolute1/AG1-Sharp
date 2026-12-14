using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Json;
using Ag1.Domain.Errors;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// Turns a message body into the JSON object an envelope carries and back, strictly: unknown and duplicate
/// members are refused (design spec §7.5).
/// </summary>
public static class IpcBody
{
    /// <summary>The JSON object for <paramref name="body"/>.</summary>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a message body of this protocol.</exception>
    public static JsonElement Encode<T>(T body)
        where T : class =>
        JsonSerializer.SerializeToElement(body, TypeInfo<T>());

    /// <summary>Reads a body of type <typeparamref name="T"/>.</summary>
    /// <exception cref="FrameProtocolException">The body is absent or does not match its schema.</exception>
    public static T Decode<T>(JsonElement? body)
        where T : class
    {
        if (body is not { } element)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The message has no body.");
        }

        try
        {
            return element.Deserialize(TypeInfo<T>())
                ?? throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The message body is null.");
        }
        catch (JsonException error)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The message body does not match its schema.", error);
        }
    }

    private static JsonTypeInfo<T> TypeInfo<T>() =>
        IpcJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
        ?? throw new NotSupportedException($"{typeof(T).Name} is not an IPC message body.");
}
