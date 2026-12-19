using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;

namespace Ag1.Providers.OpenAiResponses;

/// <summary>
/// The OpenAI Responses request for a neutral one (native adapters of 2026-12-03; never live-verified). The body holds the model,
/// the tools and the input first, then the request's own members, so that with the live state taken out one request's head and
/// history are a byte prefix of the next one's. The system prompt is the first input item, a developer message, and never the
/// top-level <c>instructions</c>, which a newer model bills without its cache. Nothing is stored on the provider's side: every
/// request carries its whole history, an earlier answer's reasoning as the encrypted item the provider gave it, sent back verbatim.
/// Another wire's reasoning, a thinking block or a foreign opaque block, is never sent.
/// </summary>
public static class ResponsesRequest
{
    /// <summary>The path of the Responses API under the profile's base URL, which names the version, as <c>https://api.openai.com/v1</c> does.</summary>
    public const string Path = "/responses";

    /// <summary>The egress request for <paramref name="request"/> to the model <paramref name="profile"/> names.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.</exception>
    public static EgressRequest Build(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        KeyValuePair<string, string>[] headers =
        [
            new("content-type", "application/json"),
            new("accept", "text/event-stream"),
        ];
        SecretHeader[] secrets = profile.SecretRef is { } secret ? [new SecretHeader("authorization", secret, "Bearer ")] : [];
        return new EgressRequest("POST", Endpoint(profile), headers, secrets, Body(request, profile), EgressScope.Of(profile));
    }

    /// <summary>The address of the Responses API under the profile's base URL: a path in the base URL is kept.</summary>
    public static Uri Endpoint(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return OpenAiRequest.Endpoint(profile, Path);
    }

    /// <summary>The body, as UTF-8 JSON.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.</exception>
    public static byte[] Body(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (request.Messages.Count > 0 && request.Messages[^1] is AssistantMessage)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "An OpenAI Responses request may not end with an answer: the model takes no prefill.");
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", profile.Model);
            ImageTool? images = request.ImageToolForTurn()?.NativeFor(profile) == true ? request.ImageToolForTurn() : null;
            WriteTools(writer, request.Tools, images);
            if (images is null && request.FunctionForTurn() is { } required)
            {
                writer.WriteBoolean("parallel_tool_calls", value: false);
                writer.WriteStartObject("tool_choice");
                writer.WriteString("type", "function");
                writer.WriteString("name", required);
                writer.WriteEndObject();
            }
            writer.WriteStartArray("input");
            // The project's instructions join the system prompt in its one developer message (2026-12-10), as on Chat Completions.
            string system = request.JoinedSystem();
            if (system.Length > 0)
            {
                WriteSaid(writer, "developer", system);
            }

            // Of the harness's states only the live one, the request's last message, is sent, as on Chat Completions (audit
            // 2026-12-02, V1): everything before it is then the history of the request before, byte for byte.
            // A function's output is sent as text here, so the pictures of tool results follow them as the harness's (row D-P8-106).
            IReadOnlyList<ModelMessage> messages = ToolPictures.Spread(request.Messages);
            ModelMessage? editMessage = images?.Source is null ? null : messages.LastOrDefault(static item => item is UserMessage);
            for (int index = 0; index < messages.Count; index++)
            {
                ModelMessage message = messages[index];
                if (ReferenceEquals(message, editMessage) && message is UserMessage target && images?.Source is { } picture)
                {
                    WriteSeen(writer, [picture], target.Text);
                }
                else if (message is not TailMessage || index == messages.Count - 1)
                {
                    WriteMessage(writer, message);
                }
            }

            writer.WriteEndArray();
            if (WriteReasoning(writer, profile.Reasoning, ModelEffortWords.Word(request.Effort)))
            {
                // The legacy way to ask for the encrypted reasoning, which a stateless request gets by default: written only with a
                // reasoning member, since a model without reasoning may refuse it.
                writer.WriteStartArray("include");
                writer.WriteStringValue("reasoning.encrypted_content");
                writer.WriteEndArray();
            }

            writer.WriteBoolean("store", value: false);
            writer.WriteBoolean("stream", value: true);
            writer.WriteNumber("max_output_tokens", Math.Min(request.MaxOutputTokens, profile.MaxOutputTokens));
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The reasoning member, and whether one was written: none for a profile whose wire sends nothing; otherwise the summary asked
    /// for, with the session's level when the model accepts it and the model's own default when not.
    /// </summary>
    private static bool WriteReasoning(Utf8JsonWriter writer, ReasoningWire? wire, string? level)
    {
        if (wire is not { EffortPath: not null })
        {
            return false;
        }

        writer.WriteStartObject("reasoning");
        if (wire.Sends(level))
        {
            writer.WriteString("effort", level);
        }

        writer.WriteString("summary", "auto");
        writer.WriteEndObject();
        return true;
    }

    private static void WriteTools(Utf8JsonWriter writer, IReadOnlyList<ToolDefinition> tools, ImageTool? images)
    {
        if (tools.Count == 0 && images is null)
        {
            return;
        }

        writer.WriteStartArray("tools");
        if (images is not null)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "image_generation");
            writer.WriteString("model", images.OpenAiModel);
            writer.WriteString("action", images.Source is not null ? "edit" : images.Required ? "generate" : "auto");
            writer.WriteEndObject();
        }

        foreach (ToolDefinition tool in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "function");
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("parameters");
            tool.InputSchema.WriteTo(writer);
            writer.WriteBoolean("strict", value: false);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (images is not null)
        {
            writer.WriteBoolean("parallel_tool_calls", value: false);
            if (images.Required)
            {
                writer.WriteStartObject("tool_choice");
                writer.WriteString("type", "image_generation");
                writer.WriteEndObject();
            }
        }
    }

    private static void WriteMessage(Utf8JsonWriter writer, ModelMessage message)
    {
        switch (message)
        {
            case UserMessage { Images: { Count: > 0 } images } user:
                WriteSeen(writer, images, user.Text);
                break;
            case UserMessage user:
                WriteSaid(writer, "user", user.Text);
                break;
            case TailMessage tail:
                WriteSaid(writer, "user", tail.Text);
                break;
            case ToolResultMessage result:
                writer.WriteStartObject();
                writer.WriteString("type", "function_call_output");
                writer.WriteString("call_id", result.ToolCallId);
                writer.WriteString("output", result.Content);
                writer.WriteEndObject();
                break;
            case AssistantMessage answer:
                WriteAnswer(writer, answer);
                break;
            default:
                throw new ArgumentException("A message of an unknown kind.", nameof(message));
        }
    }

    /// <summary>
    /// An answer's blocks as input items, in order: its text, adjacent blocks joined, as assistant messages; its reasoning items as the
    /// provider wrote them; its calls. Its thinking and any opaque block of another wire are never sent and join the text around them.
    /// </summary>
    private static void WriteAnswer(Utf8JsonWriter writer, AssistantMessage answer)
    {
        var text = new StringBuilder();
        foreach (AssistantBlock block in answer.Blocks)
        {
            switch (block)
            {
                case TextBlock said:
                    text.Append(said.Text);
                    break;
                case OpaqueBlock opaque when string.Equals(ProviderJson.TypeOf(opaque.Json), ProviderJson.ResponsesReasoning, StringComparison.Ordinal):
                    Flush(writer, text);
                    writer.WriteRawValue(opaque.Json);
                    break;
                case ToolCallBlock call:
                    Flush(writer, text);
                    writer.WriteStartObject();
                    writer.WriteString("type", "function_call");
                    writer.WriteString("call_id", call.Id);
                    writer.WriteString("name", call.Name);
                    writer.WriteString("arguments", ProviderJson.IsObject(call.ArgumentsText) ? call.ArgumentsText : "{}");
                    writer.WriteEndObject();
                    break;
                default:
                    break;
            }
        }

        Flush(writer, text);
    }

    /// <summary>The text gathered so far as one assistant message, when there is any, and the gathering emptied.</summary>
    private static void Flush(Utf8JsonWriter writer, StringBuilder text)
    {
        if (text.Length > 0)
        {
            WriteSaid(writer, "assistant", text.ToString());
            text.Clear();
        }
    }

    /// <summary>
    /// A user's message with images (2026-12-04): a content list, each image as an <c>input_image</c> with its data address before the
    /// <c>input_text</c>; an image whose bytes were not filled goes as its stated placeholder.
    /// </summary>
    private static void WriteSeen(Utf8JsonWriter writer, IReadOnlyList<ImagePart> images, string text)
    {
        writer.WriteStartObject();
        writer.WriteString("role", "user");
        writer.WriteStartArray("content");
        foreach (ImagePart image in images)
        {
            writer.WriteStartObject();
            if (image.Bytes().IsEmpty)
            {
                writer.WriteString("type", "input_text");
                writer.WriteString("text", ImageWords.Placeholder(image));
            }
            else
            {
                writer.WriteString("type", "input_image");
                writer.WriteString("image_url", image.DataAddress());
                writer.WriteString("detail", "auto");
            }

            writer.WriteEndObject();
        }

        writer.WriteStartObject();
        writer.WriteString("type", "input_text");
        writer.WriteString("text", text);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteSaid(Utf8JsonWriter writer, string role, string text)
    {
        writer.WriteStartObject();
        writer.WriteString("role", role);
        writer.WriteString("content", text);
        writer.WriteEndObject();
    }
}
