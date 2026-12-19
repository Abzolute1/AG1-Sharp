using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Contracts.Model;

// The provider-neutral shape of one model request (design spec P3.4 contract 5). Every provider adapter
// translates from this; nothing here names a provider.

/// <summary>How much reasoning effort a request asks the model for.</summary>
public enum ModelEffort
{
    /// <summary>The provider's own default.</summary>
    None = 0,

    /// <summary>Little.</summary>
    Low,

    /// <summary>A moderate amount.</summary>
    Medium,

    /// <summary>Much: the main loop's default (audit 2026-12-02, P11).</summary>
    High,

    /// <summary>More than high, for hard coding and long agentic work (P11). A provider without the level is asked for its highest below.</summary>
    XHigh,

    /// <summary>As much as the model offers (P11).</summary>
    Max,

    /// <summary>
    /// Less than low, where a model offers it (Gemini's <c>minimal</c>; native adapters of 2026-12-03). Sent only to a model whose
    /// catalog entry lists it.
    /// </summary>
    Minimal,

    /// <summary>
    /// No reasoning, where a model can turn it off by a level (OpenAI's and xAI's <c>none</c>; native adapters of 2026-12-03). Sent only
    /// to a model whose catalog entry lists it.
    /// </summary>
    Off,
}

/// <summary>One request to a model.</summary>
/// <param name="System">The system prompt.</param>
/// <param name="Messages">The conversation, oldest first.</param>
/// <param name="Tools">The tools the model may call.</param>
/// <param name="MaxOutputTokens">The most tokens the response may have.</param>
/// <param name="Effort">The reasoning effort asked for.</param>
/// <param name="Instructions">
/// The project's standing instructions as the model is shown them, framed (project instructions of 2026-12-10): part of the stable head,
/// after the system prompt and before the conversation; null when the session has none, and then the request is what it was before them.
/// </param>
public sealed record ModelRequest(
    string System,
    IReadOnlyList<ModelMessage> Messages,
    IReadOnlyList<ToolDefinition> Tools,
    int MaxOutputTokens,
    ModelEffort Effort,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Instructions = null)
{
    /// <summary>
    /// A capability for one live request from the owner. Like hydrated image bytes, this is a wire detail.
    /// It never grants a replay, a retry after a charge, or a background turn access to a renderer.
    /// </summary>
    public ImageTool? ImageToolForTurn() => LiveImages;

    private ImageTool? LiveImages { get; init; }

    private string? RequiredFunction { get; init; }

    /// <summary>Ask the selected model to supply arguments for one owner-requested function. Only that function is offered.</summary>
    public ModelRequest WithRequiredFunction(ToolDefinition tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return this with { Tools = [tool], RequiredFunction = tool.Name, LiveImages = null };
    }

    /// <summary>Only this live function request can be constrained, and only on provider wires that support it.</summary>
    public string? FunctionForTurn() =>
        Tools is [{ Name: { } name }] && string.Equals(name, RequiredFunction, StringComparison.Ordinal) ? name : null;

    /// <summary>Attach a one-shot image capability without changing the recorded request.</summary>
    public ModelRequest WithImages(ImageTool? images) => this with { LiveImages = images };

    /// <summary>
    /// The system prompt and the project's instructions as one text, the system prompt first and a blank line between them, for a wire
    /// that takes one system message: the system prompt alone when there are none.
    /// </summary>
    public string JoinedSystem() => Instructions is null ? System : System.Length == 0 ? Instructions : System + "\n\n" + Instructions;
}

/// <summary>A tool as the model sees it.</summary>
/// <param name="Name">The tool's name.</param>
/// <param name="Description">What it does, in words.</param>
/// <param name="InputSchema">The JSON Schema of its arguments.</param>
public sealed record ToolDefinition(string Name, string Description, JsonElement InputSchema);

/// <summary>One message of the conversation.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "role", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(UserMessage), "user")]
[JsonDerivedType(typeof(AssistantMessage), "assistant")]
[JsonDerivedType(typeof(ToolResultMessage), "tool-result")]
[JsonDerivedType(typeof(TailMessage), "tail")]
public abstract record ModelMessage
{
    private protected ModelMessage()
    {
    }
}

/// <summary>What the user, or the Host on the user's behalf, said.</summary>
/// <param name="Text">The text.</param>
/// <param name="Images">
/// The images the user attached, by reference (images of 2026-12-04, D-P8-75); null for none, and then nothing is written, so a message
/// without images keeps its stored bytes.
/// </param>
public sealed record UserMessage(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ImagePart>? Images = null) : ModelMessage;

/// <summary>
/// The harness's state as a request showed it (design spec §7.12.1 region 3): the request's last message when it is sent, and,
/// once the model has answered that request, recorded before the answer, so that every later request shows each answer after exactly
/// what the model saw when it wrote it (audit 2026-12-02, V1). A provider adapter decides how a recorded one is sent; it is never
/// the user's words.
/// </summary>
/// <param name="Text">The text.</param>
public sealed record TailMessage(string Text) : ModelMessage;

/// <summary>What the model answered: text, thinking and tool calls, in the order it produced them.</summary>
/// <param name="Blocks">The blocks of the answer.</param>
public sealed record AssistantMessage(IReadOnlyList<AssistantBlock> Blocks) : ModelMessage;

/// <summary>The result of one tool call, as the model is shown it.</summary>
/// <param name="ToolCallId">The model's id of the call this answers.</param>
/// <param name="Content">The result, already inside its untrusted envelope.</param>
/// <param name="IsError">Whether the call failed.</param>
/// <param name="Images">
/// The pictures the call returned, by reference, such as the preview's picture of a page (plan revision 183, row D-P8-106); null for none,
/// and then nothing is written, so a result without pictures keeps its stored bytes. They are what a page drew, and so untrusted as the
/// page's words are; each wire sends them inside the result where it can and otherwise right after the results, as the harness's.
/// </param>
public sealed record ToolResultMessage(
    string ToolCallId,
    string Content,
    bool IsError,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ImagePart>? Images = null) : ModelMessage;

/// <summary>One block of an assistant message.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(TextBlock), "text")]
[JsonDerivedType(typeof(ThinkingBlock), "thinking")]
[JsonDerivedType(typeof(ToolCallBlock), "tool-call")]
[JsonDerivedType(typeof(OpaqueBlock), "opaque")]
public abstract record AssistantBlock
{
    private protected AssistantBlock()
    {
    }
}

/// <summary>Text meant for the user.</summary>
/// <param name="Text">The text.</param>
public sealed record TextBlock(string Text) : AssistantBlock;

/// <summary>The model's reasoning.</summary>
/// <param name="Text">The text.</param>
/// <param name="Signature">
/// The provider's signature of the block, stored verbatim and sent back with it (P5.4 contract 5; plan revision 62, C1).
/// A signed block is complete. Written only when set, so a form stored without one keeps its bytes.
/// </param>
public sealed record ThinkingBlock(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Signature = null) : AssistantBlock;

/// <summary>
/// A block of the provider's own that this contract does not model, such as a redacted reasoning block or the mark
/// of a model switch (plan revision 62, C1). It is kept as the exact JSON the provider sent and sent back verbatim to
/// the same protocol only. It is never shown and never executed, and the context compiler treats it as reasoning.
/// </summary>
/// <param name="Json">The block's JSON text, as the provider wrote it.</param>
public sealed record OpaqueBlock(string Json) : AssistantBlock;

/// <summary>A request to run a tool.</summary>
/// <param name="Id">The model's id for this call.</param>
/// <param name="Name">The tool's name.</param>
/// <param name="ArgumentsText">
/// The arguments exactly as the model wrote them, byte for byte: the spelling of numbers, the order of members
/// and the whitespace are the model's. This text is what is stored and what is sent back to the model. What a
/// call is bound to — its idempotency key and action digest — is computed over the canonical form of
/// <see cref="Arguments"/>, so two spellings of the same arguments are one action.
/// </param>
[method: JsonConstructor]
public sealed record ToolCallBlock(string Id, string Name, [property: JsonPropertyName("arguments")] string ArgumentsText) : AssistantBlock
{
    /// <summary>Creates a call whose arguments are written as <paramref name="arguments"/> is.</summary>
    public ToolCallBlock(string id, string name, JsonElement arguments)
        : this(id, name, arguments.GetRawText())
    {
    }

    /// <summary>
    /// The arguments as JSON. No text at all is an empty object. Text that is not JSON is a JSON string, which
    /// no tool's schema accepts, so such a call is answered with a typed error that shows the model what it sent.
    /// </summary>
    [JsonIgnore]
    public JsonElement Arguments => Parse(ArgumentsText);

    private static JsonElement Parse(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(text, Json.ModelJsonContext.Default.String);
        }
    }
}
