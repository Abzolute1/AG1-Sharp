using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The OpenAI-compatible Chat Completions request for a neutral one (design spec P5.4 contracts 6, 7 and 13; plan
/// revision 63, design notes C2). The body holds the model, the tools and the messages
/// first, then the request's own members, so that with the tail taken out one request's head and history are a byte
/// prefix of the next one's. Reasoning is not sent back (§7.12.6 rule 4) and no effort is written, unless the profile's
/// <see cref="ReasoningWire"/>, from the shipped catalog, says so (provider setup of 2026-12-03): then the session's level goes in
/// the member it names, at the tail, and an earlier answer's reasoning goes back as its <c>reasoning_content</c> when the provider
/// requires it. The project's standing instructions, when a session has them, follow the system prompt in its one system message.
/// An explicit owner image request may require its sole tool. No trailing answer or sampling member is written except
/// the one the wire names for a level it sends (Qwen 4's non-thinking values with its Off, 2026-12-04, D-P8-94).
/// </summary>
public static class OpenAiRequest
{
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
        return new EgressRequest("POST", Endpoint(profile, profile.ChatPath ?? ProviderProfile.DefaultChatPath), headers, secrets, Body(request, profile), EgressScope.Of(profile));
    }

    /// <summary>
    /// Whether the wire keeps every harness state where it was sent, each after the first of a user's turn as what changed (the prompt-cache
    /// finding of 2026-12-11): for a server on the owner's machine or network, the same rule by which the Kernel counts what it sends.
    /// </summary>
    public static bool KeepsStates(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.KeepsHarnessStates;
    }

    /// <summary>The address of <paramref name="path"/> under the profile's base URL: a path in the base URL is kept.</summary>
    public static Uri Endpoint(ProviderProfile profile, string path)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(path);
        return new Uri(profile.BaseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + path);
    }

    /// <summary>The body, as UTF-8 JSON.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.</exception>
    public static byte[] Body(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (request.Messages.Count > 0 && request.Messages[^1] is AssistantMessage)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "An OpenAI-compatible request may not end with an answer: the model takes no prefill.");
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", profile.Model);
            WriteTools(writer, request.Tools);
            if (request.FunctionForTurn() is not null)
            {
                writer.WriteString("tool_choice", "required");
                writer.WriteBoolean("parallel_tool_calls", value: false);
            }
            writer.WriteStartArray("messages");
            // The project's instructions join the system prompt in its one message, after a blank line (2026-12-10): many local models'
            // chat templates refuse a second system message, or one that is not the first.
            string system = request.JoinedSystem();
            if (system.Length > 0)
            {
                writer.WriteStartObject();
                writer.WriteString("role", "system");
                writer.WriteString("content", system);
                writer.WriteEndObject();
            }

            bool replay = profile.Reasoning?.Replay == ReasoningReplay.ReasoningContentWithTools && request.Tools.Count > 0;
            bool inPlace = KeepsStates(profile);
            // A server on the owner's machine or network (the prompt-cache finding of 2026-12-11): every harness state stands where it was
            // sent, the first of a user's turn whole and each later one as what changed since the one before (TailText), so that each
            // request is the one before it with only new messages after it, and a server that resumes from where the last prompt ended
            // reads only what is new. Elsewhere only the live state, the request's last message, is sent (audit 2026-12-02, V1).
            // The pictures of tool results follow their results in a message of their own, since a tool message carries text (row D-P8-106).
            // A state is written whole again once the last whole one stands far back (TailText.LocalWholeAfter, review of 2026-12-11).
            IReadOnlyList<ModelMessage> messages = ToolPictures.Spread(inPlace ? TailText.InPlace(request.Messages, TailText.LocalWholeAfter) : request.Messages);
            for (int index = 0; index < messages.Count; index++)
            {
                ModelMessage message = messages[index];
                if (inPlace || message is not TailMessage || index == messages.Count - 1)
                {
                    WriteMessage(writer, message, replay);
                }
            }

            writer.WriteEndArray();
            writer.WriteBoolean("stream", value: true);
            writer.WriteStartObject("stream_options");
            writer.WriteBoolean("include_usage", value: true);
            writer.WriteEndObject();
            string limit = profile.MaxTokensField == MaxTokensField.MaxCompletionTokens ? "max_completion_tokens" : "max_tokens";
            writer.WriteNumber(limit, Math.Min(request.MaxOutputTokens, profile.MaxOutputTokens));
            if (profile.Local)
            {
                writer.WriteBoolean("cache_prompt", value: true);

                // The server's own timings with every chunk, for the live decode rate (plan revision 75, C18).
                writer.WriteBoolean("timings_per_token", value: true);

                // How far it has read a long prompt, so that the running line is not silent for minutes (2026-12-04, D-P8-74).
                writer.WriteBoolean("return_progress", value: true);
            }

            string? level = ModelEffortWords.Word(request.Effort);
            WriteEffort(writer, profile.Reasoning, level);
            if (profile.Reasoning?.SamplingFor(level) is { } sampling)
            {
                writer.WriteNumber("temperature", sampling.Temperature);
                writer.WriteNumber("top_p", sampling.TopP);
                writer.WriteNumber("top_k", sampling.TopK);
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The session's level in the member the catalog names for the model, nested along its dotted path; nothing when the model's wire
    /// sends none, the session asks for the model's own default, or the level is not one the model accepts.
    /// </summary>
    private static void WriteEffort(Utf8JsonWriter writer, ReasoningWire? wire, string? level)
    {
        if (wire is not { EffortPath: { } path } || level is null || !wire.Sends(level))
        {
            return;
        }

        string[] parts = path.Split('.');
        for (int index = 0; index < parts.Length - 1; index++)
        {
            writer.WriteStartObject(parts[index]);
        }

        writer.WriteString(parts[^1], wire.WireWord(level));
        for (int index = 0; index < parts.Length - 1; index++)
        {
            writer.WriteEndObject();
        }
    }

    private static void WriteTools(Utf8JsonWriter writer, IReadOnlyList<ToolDefinition> tools)
    {
        if (tools.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("tools");
        foreach (ToolDefinition tool in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "function");
            writer.WriteStartObject("function");
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("parameters");
            tool.InputSchema.WriteTo(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteMessage(Utf8JsonWriter writer, ModelMessage message, bool replay)
    {
        switch (message)
        {
            case UserMessage { Images: { Count: > 0 } images } user:
                // Images (2026-12-04): a content array, each image as an image_url part with its data address before the words, the
                // form OpenAI and llama.cpp's server both take; an image whose bytes were not filled goes as its stated placeholder.
                writer.WriteStartObject();
                writer.WriteString("role", "user");
                writer.WriteStartArray("content");
                foreach (ImagePart image in images)
                {
                    writer.WriteStartObject();
                    if (image.Bytes().IsEmpty)
                    {
                        writer.WriteString("type", "text");
                        writer.WriteString("text", ImageWords.Placeholder(image));
                    }
                    else
                    {
                        writer.WriteString("type", "image_url");
                        writer.WriteStartObject("image_url");
                        writer.WriteString("url", image.DataAddress());
                        writer.WriteEndObject();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", user.Text);
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteEndObject();
                break;
            case UserMessage user:
                writer.WriteStartObject();
                writer.WriteString("role", "user");
                writer.WriteString("content", user.Text);
                writer.WriteEndObject();
                break;
            case TailMessage tail:
                writer.WriteStartObject();
                writer.WriteString("role", "user");
                writer.WriteString("content", tail.Text);
                writer.WriteEndObject();
                break;
            case ToolResultMessage result:
                writer.WriteStartObject();
                writer.WriteString("role", "tool");
                writer.WriteString("tool_call_id", result.ToolCallId);
                writer.WriteString("content", result.Content);
                writer.WriteEndObject();
                break;
            case AssistantMessage answer:
                WriteAnswer(writer, answer, replay);
                break;
            default:
                throw new ArgumentException("A message of an unknown kind.", nameof(message));
        }
    }

    /// <summary>
    /// An answer's text, joined, and its calls; its opaque blocks are never sent, and its reasoning only with <paramref name="replay"/>,
    /// joined, as <c>reasoning_content</c>; an answer with neither text nor calls is left out.
    /// </summary>
    private static void WriteAnswer(Utf8JsonWriter writer, AssistantMessage answer, bool replay)
    {
        var text = new StringBuilder();
        var reasoning = new StringBuilder();
        var calls = new List<ToolCallBlock>();
        foreach (AssistantBlock block in answer.Blocks)
        {
            switch (block)
            {
                case TextBlock said:
                    text.Append(said.Text);
                    break;
                case ThinkingBlock thought when replay:
                    reasoning.Append(thought.Text);
                    break;
                case ToolCallBlock call:
                    calls.Add(call);
                    break;
                default:
                    break;
            }
        }

        if (text.Length == 0 && calls.Count == 0)
        {
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("role", "assistant");
        if (text.Length > 0)
        {
            writer.WriteString("content", text.ToString());
        }
        else
        {
            writer.WriteNull("content");
        }

        if (reasoning.Length > 0)
        {
            writer.WriteString("reasoning_content", reasoning.ToString());
        }

        if (calls.Count > 0)
        {
            writer.WriteStartArray("tool_calls");
            foreach (ToolCallBlock call in calls)
            {
                writer.WriteStartObject();
                writer.WriteString("id", call.Id);
                writer.WriteString("type", "function");
                writer.WriteStartObject("function");
                writer.WriteString("name", call.Name);
                writer.WriteString("arguments", ProviderJson.IsObject(call.ArgumentsText) ? call.ArgumentsText : "{}");
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }
}
