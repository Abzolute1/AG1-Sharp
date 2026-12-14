using System.Buffers;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Providers.Anthropic;

/// <summary>
/// The Anthropic Messages request for a neutral one (design spec P5.4 contracts 5 and 13; plan revision 62,
/// design notes C2 and C3). The body holds the head and the history first, then the
/// request's own members, so that with the two breakpoint markers taken out one request's head and history are a byte
/// prefix of the next one's. The project's standing instructions, when a session has them, are a second system block after the system
/// prompt's. Nothing the contract forbids is ever written: no sampling member, no thinking budget, no
/// forced tool choice, no trailing answer.
/// </summary>
public static class AnthropicRequest
{
    /// <summary>The API version every request names.</summary>
    public const string Version = "2026-10-21";

    /// <summary>The beta that lets a declined request be answered by a fallback model (contract 5).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    /// <summary>The beta that lets the request say what the API does with a thinking block whose prefix changed (B-P5-01).</summary>
    public const string BindingBeta = "thinking-binding-controls-2026-08-01";

    /// <summary>The beta of turn-scoped system messages, sent only with <see cref="ProviderProfile.TurnScopedTails"/> (audit 2026-12-02, V1).</summary>
    public const string ClearAtBeta = "mid-conversation-system-clear-at-2026-08-21";

    /// <summary>The egress request for <paramref name="request"/> to the model <paramref name="profile"/> names.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.</exception>
    public static EgressRequest Build(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        List<KeyValuePair<string, string>> headers =
        [
            new("anthropic-version", Version),
            new("content-type", "application/json"),
            new("accept", "text/event-stream"),
        ];
        string betas = (profile.RefusalFallback == RefusalFallback.Default ? FallbackBeta + "," + BindingBeta : BindingBeta) + (profile.TurnScopedTails ? "," + ClearAtBeta : string.Empty);
        headers.Add(new("anthropic-beta", betas));
        SecretHeader[] secrets = profile.SecretRef is { } secret ? [new SecretHeader("x-api-key", secret)] : [];
        return new EgressRequest("POST", Endpoint(profile), headers, secrets, Body(request, profile), EgressScope.Of(profile));
    }

    /// <summary>The address of the Messages API under the profile's base URL: a path in the base URL is kept.</summary>
    public static Uri Endpoint(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new Uri(profile.BaseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/v1/messages");
    }

    /// <summary>The body, as UTF-8 JSON.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer.</exception>
    public static byte[] Body(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (request.Messages.Count > 0 && request.Messages[^1] is AssistantMessage)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "An Anthropic request may not end with an answer: the model takes no prefill.");
        }

        List<Turn> turns = Turns(request.Messages, profile.TurnScopedTails);
        Part? marked = Breakpoint(turns);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", profile.Model);
            WriteSystem(writer, request);

            WriteTools(writer, request.Tools);
            writer.WriteStartArray("messages");
            foreach (Turn turn in turns)
            {
                writer.WriteStartObject();
                writer.WriteString("role", turn.Role);
                if (string.Equals(turn.Role, "system", StringComparison.Ordinal))
                {
                    // A turn-scoped state: text only, no breakpoint, cleared by the API at the next user message.
                    writer.WriteString("clear_at", "next_user_message");
                    writer.WriteString("content", turn.Parts[0].TextOf);
                    writer.WriteEndObject();
                    continue;
                }

                writer.WriteStartArray("content");
                foreach (Part part in turn.Parts)
                {
                    part.Write(writer, ReferenceEquals(part, marked));
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteNumber("max_tokens", Math.Min(request.MaxOutputTokens, profile.MaxOutputTokens));
            writer.WriteBoolean("stream", value: true);
            WriteReasoning(writer, profile, Effort(request.Effort) ?? profile.Effort);

            if (profile.RefusalFallback == RefusalFallback.Default)
            {
                writer.WriteString("fallbacks", "default");
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// The system prompt as the one string it always was; with the project's standing instructions (2026-12-10), as two text blocks, the
    /// system prompt's first, so that the system prompt is the same block in every workspace.
    /// </summary>
    private static void WriteSystem(Utf8JsonWriter writer, ModelRequest request)
    {
        if (request.Instructions is not { } instructions)
        {
            if (request.System.Length > 0)
            {
                writer.WriteString("system", request.System);
            }

            return;
        }

        writer.WriteStartArray("system");
        foreach (string text in (ReadOnlySpan<string>)[request.System, instructions])
        {
            if (text.Length > 0)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", text);
                writer.WriteEndObject();
            }
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Adaptive thinking with its summaries and the binding control, and the effort in <c>output_config.effort</c>; with a catalog's
    /// <see cref="ReasoningWire"/> (provider setup of 2026-12-03), only a level the model accepts, and with a silent one, a model the
    /// catalog does not know, nothing of either.
    /// </summary>
    private static void WriteReasoning(Utf8JsonWriter writer, ProviderProfile profile, string? effort)
    {
        if (profile.Reasoning is { EffortPath: null })
        {
            return;
        }

        writer.WriteStartObject("thinking");
        writer.WriteString("type", "adaptive");
        writer.WriteString("display", "summarized");
        writer.WriteStartObject("block_binding");
        writer.WriteString("prefix_mismatch_behavior", "drop_block");
        writer.WriteEndObject();
        writer.WriteEndObject();
        if (effort is not null && (profile.Reasoning is null ? ModelEffortWords.All.Contains(effort, StringComparer.Ordinal) : profile.Reasoning.Sends(effort)))
        {
            writer.WriteStartObject("output_config");
            writer.WriteString("effort", effort);
            writer.WriteEndObject();
        }
    }

    /// <summary>The word of <c>output_config.effort</c> for an effort (audit 2026-12-02, P11); none leaves the profile's or the model's default.</summary>
    private static string? Effort(ModelEffort effort) => ModelEffortWords.Word(effort);

    private static void WriteTools(Utf8JsonWriter writer, IReadOnlyList<ToolDefinition> tools)
    {
        if (tools.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("tools");
        for (int index = 0; index < tools.Count; index++)
        {
            ToolDefinition tool = tools[index];
            writer.WriteStartObject();
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("input_schema");
            tool.InputSchema.WriteTo(writer);
            writer.WriteBoolean("eager_input_streaming", value: true);
            if (index == tools.Count - 1)
            {
                Part.WriteBreakpoint(writer);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// The Anthropic messages: the neutral ones in order, consecutive messages of one role joined. A harness state stands where it
    /// was sent, the user turn after the prompt or the tool results it followed, so that every answer comes after exactly what the
    /// model saw (audit 2026-12-02, V1): the first of a user's turn whole, each later one with what changed since the one before
    /// (<see cref="TailText"/>). With <see cref="ProviderProfile.TurnScopedTails"/> each is instead a whole system message that the
    /// API clears at the next user message.
    /// </summary>
    private static List<Turn> Turns(IReadOnlyList<ModelMessage> messages, bool turnScoped)
    {
        var turns = new List<Turn>();
        string? previous = null;
        for (int index = 0; index < messages.Count; index++)
        {
            bool tail = index == messages.Count - 1;
            previous = messages[index] is UserMessage ? null : previous;
            (string role, List<Part> parts) = messages[index] switch
            {
                UserMessage user => ("user", Part.User(user, tail)),
                TailMessage state when turnScoped => ("system", [Part.Text(state.Text, tail: true)]),
                TailMessage state => ("user", [Part.Text(TailText.Of(state.Text, previous), tail)]),
                ToolResultMessage result => ("user", [Part.Result(result)]),
                AssistantMessage answer => ("assistant", Answer(answer)),
                _ => throw new ArgumentException("A message of an unknown kind.", nameof(messages)),
            };
            previous = messages[index] is TailMessage sent ? sent.Text : previous;

            if (parts.Count == 0)
            {
                continue;
            }

            if (turns.Count > 0 && string.Equals(turns[^1].Role, role, StringComparison.Ordinal) && !string.Equals(role, "system", StringComparison.Ordinal))
            {
                turns[^1].Parts.AddRange(parts);
            }
            else
            {
                turns.Add(new Turn(role, parts));
            }
        }

        return turns;
    }

    /// <summary>
    /// The blocks of an answer that can be sent: a thinking block only with its signature, an opaque block only when it is one of this
    /// wire's (<see cref="ProviderJson.IsAnthropicBlock"/>), so that another wire's reasoning never reaches it after a switch of model.
    /// </summary>
    private static List<Part> Answer(AssistantMessage answer)
    {
        var parts = new List<Part>();
        foreach (AssistantBlock block in answer.Blocks)
        {
            switch (block)
            {
                case TextBlock { Text.Length: > 0 } text:
                    parts.Add(Part.Text(text.Text, tail: false));
                    break;
                case ThinkingBlock { Signature: { } signature } thinking:
                    parts.Add(Part.Thinking(thinking.Text, signature));
                    break;
                case ToolCallBlock call:
                    parts.Add(Part.Call(call));
                    break;
                case OpaqueBlock opaque when ProviderJson.IsAnthropicBlock(opaque.Json):
                    parts.Add(Part.Opaque(opaque.Json));
                    break;
                default:
                    break;
            }
        }

        return parts;
    }

    /// <summary>The history's last block that may carry a breakpoint: text, a tool call or a tool result, never the tail.</summary>
    private static Part? Breakpoint(List<Turn> turns)
    {
        for (int turn = turns.Count - 1; turn >= 0; turn--)
        {
            for (int part = turns[turn].Parts.Count - 1; part >= 0; part--)
            {
                if (turns[turn].Parts[part] is { Tail: false, Markable: true } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private sealed record Turn(string Role, List<Part> Parts);
}
