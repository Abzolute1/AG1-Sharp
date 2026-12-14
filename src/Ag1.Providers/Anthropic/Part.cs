using System.Text.Json;
using Ag1.Contracts.Model;

namespace Ag1.Providers.Anthropic;

/// <summary>One content block of an Anthropic request, written in the order its members are named here.</summary>
internal sealed class Part
{
    private readonly Kind _kind;
    private readonly string _text;
    private readonly string _id;
    private readonly string _name;
    private readonly bool _error;
    private IReadOnlyList<ImagePart>? _images;

    private Part(Kind kind, string text, string id = "", string name = "", bool error = false, bool tail = false)
    {
        _kind = kind;
        _text = text;
        _id = id;
        _name = name;
        _error = error;
        Tail = tail;
    }

    private enum Kind
    {
        Text,
        Result,
        Call,
        Thinking,
        Opaque,
        Image,
    }

    /// <summary>Whether this is the request's tail, which never carries a breakpoint and is never part of the cached prefix.</summary>
    public bool Tail { get; }

    /// <summary>The text of a text block.</summary>
    public string TextOf => _text;

    /// <summary>Whether the API takes a breakpoint on a block of this kind.</summary>
    public bool Markable => _kind is Kind.Text or Kind.Result or Kind.Call;

    public static Part Text(string text, bool tail) => new(Kind.Text, text, tail: tail);

    /// <summary>
    /// A tool's result; with pictures (row D-P8-106) its content is a list, the text first and then each picture as an image block, which
    /// the API takes inside a tool result; a picture whose bytes were not filled is said in words instead.
    /// </summary>
    public static Part Result(ToolResultMessage result) =>
        new(Kind.Result, result.Content, result.ToolCallId, error: result.IsError) { _images = result.Images is { Count: > 0 } images ? images : null };

    /// <summary>A tool call, its input the model's own text when that is one JSON object, and an empty object otherwise.</summary>
    public static Part Call(ToolCallBlock call) =>
        new(Kind.Call, ProviderJson.IsObject(call.ArgumentsText) ? call.ArgumentsText : "{}", call.Id, call.Name);

    /// <summary>A signed thinking block: <paramref name="text"/> is its text, the signature goes back with it.</summary>
    public static Part Thinking(string text, string signature) => new(Kind.Thinking, text, signature);

    public static Part Opaque(string json) => new(Kind.Opaque, json);

    /// <summary>
    /// The parts of a user's message (images of 2026-12-04): each image as a base64 image block before the words, as Anthropic advises;
    /// an image whose bytes were not filled goes as its stated placeholder, never as nothing.
    /// </summary>
    public static List<Part> User(UserMessage user, bool tail)
    {
        var parts = new List<Part>((user.Images?.Count ?? 0) + 1);
        foreach (ImagePart image in user.Images ?? [])
        {
            parts.Add(image.Bytes().IsEmpty ? Text(ImageWords.Placeholder(image), tail: false) : new Part(Kind.Image, image.Base64(), image.MediaType));
        }

        parts.Add(Text(user.Text, tail));
        return parts;
    }

    /// <summary>A result's content: its text as a string, or with pictures a list of its text and its images.</summary>
    private void WriteResultContent(Utf8JsonWriter writer)
    {
        if (_images is not { } images)
        {
            writer.WriteString("content", _text);
            return;
        }

        writer.WriteStartArray("content");
        Text(_text, tail: false).Write(writer, breakpoint: false);
        foreach (ImagePart image in images)
        {
            (image.Bytes().IsEmpty ? Text(ImageWords.PicturePlaceholder(image), tail: false) : new Part(Kind.Image, image.Base64(), image.MediaType)).Write(writer, breakpoint: false);
        }

        writer.WriteEndArray();
    }

    /// <summary>The breakpoint marker of contract 13.</summary>
    public static void WriteBreakpoint(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("cache_control");
        writer.WriteString("type", "ephemeral");
        writer.WriteEndObject();
    }

    public void Write(Utf8JsonWriter writer, bool breakpoint)
    {
        switch (_kind)
        {
            case Kind.Opaque:
                writer.WriteRawValue(_text);
                return;
            case Kind.Image:
                writer.WriteStartObject();
                writer.WriteString("type", "image");
                writer.WriteStartObject("source");
                writer.WriteString("type", "base64");
                writer.WriteString("media_type", _id);
                writer.WriteString("data", _text);
                writer.WriteEndObject();
                writer.WriteEndObject();
                return;
            case Kind.Thinking:
                writer.WriteStartObject();
                writer.WriteString("type", "thinking");
                writer.WriteString("thinking", _text);
                writer.WriteString("signature", _id);
                writer.WriteEndObject();
                return;
            case Kind.Call:
                writer.WriteStartObject();
                writer.WriteString("type", "tool_use");
                writer.WriteString("id", _id);
                writer.WriteString("name", _name);
                writer.WritePropertyName("input");
                writer.WriteRawValue(_text);
                break;
            case Kind.Result:
                writer.WriteStartObject();
                writer.WriteString("type", "tool_result");
                writer.WriteString("tool_use_id", _id);
                WriteResultContent(writer);
                if (_error)
                {
                    writer.WriteBoolean("is_error", value: true);
                }

                break;
            default:
                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", _text);
                break;
        }

        if (breakpoint)
        {
            WriteBreakpoint(writer);
        }

        writer.WriteEndObject();
    }
}
