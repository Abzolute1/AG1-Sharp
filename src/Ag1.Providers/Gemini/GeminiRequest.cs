using System.Buffers;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Providers.Gemini;

/// <summary>
/// The Gemini <c>streamGenerateContent</c> request for a neutral one (native adapters of 2026-12-03; never live-verified). The body
/// holds the system instruction (the system prompt, then the project's standing instructions as a second part when a session has them),
/// the tools and the contents first, then the generation settings, so that with the live state taken
/// out one request's head and history are a byte prefix of the next one's. Thought summaries are never sent back; the thought
/// signatures Gemini gave are, each on the part it came on. Thinking is asked for only when the profile's <see cref="ReasoningWire"/>,
/// from the shipped catalog, is not silent, and the session's level only when the model accepts it. No thinking budget is written,
/// nor any sampling member or forced tool choice.
/// </summary>
public static class GeminiRequest
{
    /// <summary>
    /// The start of a call id the adapter made for a call Gemini gave none (<see cref="GeminiEvents"/>). Such an id is the harness's
    /// own: it is never sent back to Gemini, on the call or on its result.
    /// </summary>
    public const string MintedIdPrefix = "gemini-call-";

    /// <summary>The API version a base URL without a path is given.</summary>
    public const string DefaultVersionPath = "/v1beta";

    /// <summary>The egress request for <paramref name="request"/> to the model <paramref name="profile"/> names.</summary>
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer, or holds a tool result that answers no earlier call.
    /// </exception>
    public static EgressRequest Build(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        KeyValuePair<string, string>[] headers =
        [
            new("content-type", "application/json"),
            new("accept", "text/event-stream"),
        ];
        SecretHeader[] secrets = profile.SecretRef is { } secret ? [new SecretHeader("x-goog-api-key", secret)] : [];
        return new EgressRequest("POST", Endpoint(profile), headers, secrets, Body(request, profile), EgressScope.Of(profile));
    }

    /// <summary>
    /// The streaming address of the profile's model, <c>{base}/models/{model}:streamGenerateContent?alt=sse</c>: a path in the base URL
    /// is kept, and one without a path is given <see cref="DefaultVersionPath"/>. A model named as Gemini's model list names it, with
    /// <c>models/</c> before it, is the same model; the name is escaped, so nothing in it can change the address.
    /// </summary>
    public static Uri Endpoint(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string path = profile.BaseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/');
        string root = profile.BaseUrl.AbsolutePath is "" or "/" ? path + DefaultVersionPath : path;
        string model = profile.Model.StartsWith("models/", StringComparison.Ordinal) ? profile.Model["models/".Length..] : profile.Model;
        return new Uri(root + "/models/" + Uri.EscapeDataString(model) + ":streamGenerateContent?alt=sse");
    }

    /// <summary>The body, as UTF-8 JSON.</summary>
    /// <exception cref="Ag1Exception">
    /// <see cref="ErrorCodes.ProviderRequestInvalid"/>: the request ends with an answer, or holds a tool result that answers no earlier call.
    /// </exception>
    public static byte[] Body(ModelRequest request, ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(profile);
        if (request.Messages.Count > 0 && request.Messages[^1] is AssistantMessage)
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "A Gemini request may not end with an answer: the model takes no prefill.");
        }

        // The pictures of tool results join the results' turn after them, as the harness's (row D-P8-106).
        List<GeminiContents.Turn> turns = GeminiContents.Of(ToolPictures.Spread(request.Messages));
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            // The project's instructions are a second part of the system instruction, after the system prompt's (2026-12-10).
            string[] system = [.. new[] { request.System, request.Instructions ?? string.Empty }.Where(static text => text.Length > 0)];
            if (system.Length > 0)
            {
                writer.WriteStartObject("systemInstruction");
                writer.WriteStartArray("parts");
                foreach (string text in system)
                {
                    writer.WriteStartObject();
                    writer.WriteString("text", text);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            WriteTools(writer, request.Tools);
            if (request.FunctionForTurn() is { } required)
            {
                writer.WriteStartObject("toolConfig");
                writer.WriteStartObject("functionCallingConfig");
                writer.WriteString("mode", "ANY");
                writer.WriteStartArray("allowedFunctionNames");
                writer.WriteStringValue(required);
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteStartArray("contents");
            foreach (GeminiContents.Turn turn in turns)
            {
                writer.WriteStartObject();
                writer.WriteString("role", turn.Role);
                writer.WriteStartArray("parts");
                foreach (GeminiPart part in turn.Parts)
                {
                    part.Write(writer);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartObject("generationConfig");
            writer.WriteNumber("maxOutputTokens", Math.Min(request.MaxOutputTokens, profile.MaxOutputTokens));
            WriteThinking(writer, profile.Reasoning, ModelEffortWords.Word(request.Effort));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary><paramref name="id"/> when Gemini gave it; null for an id the adapter made, which is never sent back.</summary>
    internal static string? Given(string id) => id.StartsWith(MintedIdPrefix, StringComparison.Ordinal) ? null : id;

    /// <summary>
    /// Thought summaries, and the session's level in <c>thinkingLevel</c> when the model accepts it; nothing at all without a catalog
    /// wire or with a silent one (no <see cref="ReasoningWire.EffortPath"/>), which is what a model the catalog does not know gets.
    /// </summary>
    private static void WriteThinking(Utf8JsonWriter writer, ReasoningWire? wire, string? level)
    {
        if (wire is not { EffortPath: not null })
        {
            return;
        }

        writer.WriteStartObject("thinkingConfig");
        if (wire.Sends(level))
        {
            writer.WriteString("thinkingLevel", level);
        }

        writer.WriteBoolean("includeThoughts", value: true);
        writer.WriteEndObject();
    }

    /// <summary>The tools as function declarations, each schema as it is, in <c>parametersJsonSchema</c>, which takes full JSON Schema.</summary>
    private static void WriteTools(Utf8JsonWriter writer, IReadOnlyList<ToolDefinition> tools)
    {
        if (tools.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("tools");
        writer.WriteStartObject();
        writer.WriteStartArray("functionDeclarations");
        foreach (ToolDefinition tool in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("parametersJsonSchema");
            tool.InputSchema.WriteTo(writer);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndArray();
    }
}
