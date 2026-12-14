using System.Text.Json;
using Ag1.Contracts.Model;

namespace Ag1.Providers.Gemini;

/// <summary>
/// One part of a Gemini request's content, written in the order its members are named here. A part carries at most one thought
/// signature, the one Gemini gave the part it was sent back from; two signatures are never joined on one part.
/// </summary>
internal sealed class GeminiPart
{
    private readonly Kind _kind;
    private readonly string _text;
    private readonly string _name;
    private readonly string? _id;
    private readonly bool _error;
    private readonly string? _signature;

    private GeminiPart(Kind kind, string text, string name = "", string? id = null, bool error = false, string? signature = null)
    {
        _kind = kind;
        _text = text;
        _name = name;
        _id = id;
        _error = error;
        _signature = signature;
    }

    private enum Kind
    {
        Text,
        Call,
        Result,
        Image,
    }

    /// <summary>Text, with the signature that came on it; an empty text with a signature is a signature Gemini sent on a part of its own.</summary>
    public static GeminiPart Text(string text, string? signature) => new(Kind.Text, text, signature: signature);

    /// <summary>
    /// A function call: its arguments the model's own text when that is one JSON object and an empty object otherwise; its id only when
    /// Gemini gave it, never one the adapter made (<see cref="GeminiRequest.MintedIdPrefix"/>).
    /// </summary>
    public static GeminiPart Call(ToolCallBlock call, string? signature) =>
        new(Kind.Call, ProviderJson.IsObject(call.ArgumentsText) ? call.ArgumentsText : "{}", call.Name, GeminiRequest.Given(call.Id), signature: signature);

    /// <summary>A function's response, under the name of the call it answers, with that call's id only when Gemini gave it.</summary>
    public static GeminiPart Result(ToolResultMessage result, string name) =>
        new(Kind.Result, result.Content, name, GeminiRequest.Given(result.ToolCallId), result.IsError);

    /// <summary>
    /// The parts of a user's message (images of 2026-12-04): each image as <c>inlineData</c> with its MIME type and base64 bytes before the
    /// words; an image whose bytes were not filled goes as its stated placeholder.
    /// </summary>
    public static List<GeminiPart> User(UserMessage user)
    {
        var parts = new List<GeminiPart>((user.Images?.Count ?? 0) + 1);
        foreach (ImagePart image in user.Images ?? [])
        {
            parts.Add(image.Bytes().IsEmpty ? Text(ImageWords.Placeholder(image), signature: null) : new GeminiPart(Kind.Image, image.Base64(), image.MediaType));
        }

        parts.Add(Text(user.Text, signature: null));
        return parts;
    }

    public void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        switch (_kind)
        {
            case Kind.Image:
                writer.WriteStartObject("inlineData");
                writer.WriteString("mimeType", _name);
                writer.WriteString("data", _text);
                writer.WriteEndObject();
                break;
            case Kind.Call:
                writer.WriteStartObject("functionCall");
                writer.WriteString("name", _name);
                writer.WritePropertyName("args");
                writer.WriteRawValue(_text);
                WriteId(writer);
                writer.WriteEndObject();
                break;
            case Kind.Result:
                writer.WriteStartObject("functionResponse");
                writer.WriteString("name", _name);
                WriteId(writer);
                writer.WriteStartObject("response");
                writer.WriteString(_error ? "error" : "output", _text);
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;
            default:
                writer.WriteString("text", _text);
                break;
        }

        if (_signature is not null)
        {
            writer.WriteString(ProviderJson.GeminiSignature, _signature);
        }

        writer.WriteEndObject();
    }

    private void WriteId(Utf8JsonWriter writer)
    {
        if (_id is not null)
        {
            writer.WriteString("id", _id);
        }
    }
}
