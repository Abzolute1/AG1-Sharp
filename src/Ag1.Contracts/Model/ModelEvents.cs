using System.Text.Json.Serialization;
using Ag1.Domain.Errors;

namespace Ag1.Contracts.Model;

// The events of a model's response stream (design spec P3.4 contract 5). A stream that ends without a stop
// event is an error of class External.

/// <summary>Why a response ended.</summary>
public enum StopReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>The model finished its turn.</summary>
    EndTurn,

    /// <summary>The model wants tools run and their results returned.</summary>
    ToolUse,

    /// <summary>The response reached its token limit.</summary>
    MaxTokens,

    /// <summary>The model declined to answer.</summary>
    Refusal,

    /// <summary>The provider paused a long turn; the same request continues it.</summary>
    PauseTurn,
}

/// <summary>One event of a response stream.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "event", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(TextDelta), "text-delta")]
[JsonDerivedType(typeof(ThinkingDelta), "thinking-delta")]
[JsonDerivedType(typeof(ToolCallStart), "tool-call-start")]
[JsonDerivedType(typeof(ToolCallArgsDelta), "tool-call-args-delta")]
[JsonDerivedType(typeof(ToolCallEnd), "tool-call-end")]
[JsonDerivedType(typeof(Usage), "usage")]
[JsonDerivedType(typeof(Stop), "stop")]
[JsonDerivedType(typeof(Error), "error")]
[JsonDerivedType(typeof(ThinkingSignature), "thinking-signature")]
[JsonDerivedType(typeof(OpaqueContent), "opaque")]
[JsonDerivedType(typeof(Timing), "timing")]
[JsonDerivedType(typeof(RequestSent), "request-sent")]
[JsonDerivedType(typeof(PromptProgress), "prompt-progress")]
[JsonDerivedType(typeof(ImageRendering), "image-rendering")]
[JsonDerivedType(typeof(AnswerImage), "answer-image")]
[JsonDerivedType(typeof(ImageOutput), "image-output")]
public abstract record ModelEvent
{
    private protected ModelEvent()
    {
    }
}

/// <summary>More text for the user.</summary>
/// <param name="Text">The text to append.</param>
public sealed record TextDelta(string Text) : ModelEvent;

/// <summary>More of the model's reasoning.</summary>
/// <param name="Text">The text to append.</param>
public sealed record ThinkingDelta(string Text) : ModelEvent;

/// <summary>A tool call begins.</summary>
/// <param name="Id">The model's id for the call.</param>
/// <param name="Name">The tool's name.</param>
public sealed record ToolCallStart(string Id, string Name) : ModelEvent;

/// <summary>More of a tool call's arguments, as a fragment of JSON text.</summary>
/// <param name="Id">The call the fragment belongs to.</param>
/// <param name="Delta">The fragment to append.</param>
public sealed record ToolCallArgsDelta(string Id, string Delta) : ModelEvent;

/// <summary>A tool call's arguments are complete.</summary>
/// <param name="Id">The call that ended.</param>
public sealed record ToolCallEnd(string Id) : ModelEvent;

/// <summary>What the request cost: an increment, which the reader adds to the ones before it.</summary>
/// <param name="Input">Input tokens: every one, read from a provider's cache, written to it or neither (plan revision 62, C1).</param>
/// <param name="Output">Output tokens: every one the model generated, its reasoning included.</param>
/// <param name="CachedInput">
/// The part of <paramref name="Input"/> the provider read from its cache. Written only when not 0, so a form stored
/// without it keeps its bytes.
/// </param>
/// <param name="CacheWrite">
/// The part of <paramref name="Input"/> the provider wrote to its cache, which it bills apart (cost meter of 2026-12-03); written
/// only when not 0.
/// </param>
/// <param name="CacheWriteLong">
/// The part of <paramref name="CacheWrite"/> written for the provider's longer lifetime (Anthropic's hour, OpenAI's twelve hours),
/// which costs more; written only when not 0.
/// </param>
/// <param name="Reasoning">The part of <paramref name="Output"/> that was the model's reasoning; written only when not 0.</param>
public sealed record Usage(
    int Input,
    int Output,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CachedInput = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CacheWrite = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CacheWriteLong = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Reasoning = 0) : ModelEvent;

/// <summary>
/// The provider's signature of the answer's open thinking block, which closes it (plan revision 62, C1). A signature
/// with no thinking text before it signs a block of empty text.
/// </summary>
/// <param name="Signature">The signature, verbatim.</param>
public sealed record ThinkingSignature(string Signature) : ModelEvent;

/// <summary>A block this contract does not model, complete, as the provider wrote it (plan revision 62, C1).</summary>
/// <param name="Json">The block's JSON text.</param>
/// <param name="Boundary">
/// Whether the block marks a switch of model in the middle of the answer: every thinking block, tool call and opaque
/// block before it is void, so it is never executed and never sent back. Text before it stays.
/// </param>
public sealed record OpaqueContent(
    string Json,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Boundary = false) : ModelEvent;

/// <summary>
/// The server's own measure of the request so far (plan revision 75, design notes C18): cumulative,
/// so the latest one holds. The assembled answer ignores it, and a provider that reports no timings sends none.
/// </summary>
/// <param name="PromptTokens">The prompt tokens the server processed; those it read from its cache are not counted.</param>
/// <param name="PromptMicros">The time it took to process them, in microseconds.</param>
/// <param name="Generated">The tokens it generated.</param>
/// <param name="GeneratedMicros">The time it took to generate them, in microseconds.</param>
public sealed record Timing(int PromptTokens, long PromptMicros, int Generated, long GeneratedMicros) : ModelEvent
{
    /// <summary>The server's decode rate in tokens per second, or 0 before it has generated for any time.</summary>
    [JsonIgnore]
    public double TokensPerSecond => GeneratedMicros > 0 ? Generated * 1_000_000.0 / GeneratedMicros : 0;
}

/// <summary>
/// The body the provider's adapter sent for the request, by digest (audit 2026-12-02, V15): the first event of a response, so that the
/// journal names the wire bytes that left as well as the request they were laid out from. The assembled answer ignores it but for the digest.
/// </summary>
/// <param name="BodySha256">The SHA-256 of the body's bytes, as <c>sha256:</c> and 64 lower-case hex digits.</param>
/// <param name="BodyBytes">The body's size in bytes.</param>
public sealed record RequestSent(string BodySha256, long BodyBytes) : ModelEvent;

/// <summary>
/// How far a server on this PC has read the prompt before it answers (the second live campaign of 2026-12-04): llama.cpp's
/// <c>prompt_progress</c>, sent once for each batch it reads when the request asks for it. For the running line only: the Kernel
/// shows it and never stores it, and the assembled answer ignores it.
/// </summary>
/// <param name="Processed">The prompt tokens read so far, those taken from the server's cache included.</param>
/// <param name="Total">The prompt's tokens.</param>
/// <param name="Cached">The tokens the server took from its cache instead of reading them.</param>
public sealed record PromptProgress(int Processed, int Total, int Cached) : ModelEvent;

/// <summary>The image tool has started. A live status only, with no picture, prompt or estimate.</summary>
public sealed record ImageRendering : ModelEvent;

/// <summary>
/// A picture shown with the answer (images out of 2026-12-05, row D-P8-110): the Host took it into the blob store when the answer was
/// final, so the transcript shows the same picture after a restart and after its file changed or went. A picture the answer names as a
/// Markdown image (<see cref="AnswerPictures"/>) is named by its <paramref name="Target"/>; one the model returned itself is named
/// <c>model-image:</c> and its number. A picture that cannot be shown keeps its target and the one sentence that says why. The assembled
/// answer ignores it: what the model is sent back is its text alone.
/// </summary>
/// <param name="Target">The picture's key: <see cref="AnswerPictures.Key"/> of the address the answer gave, or <c>model-image:</c> and a number.</param>
/// <param name="Digest">The stored picture's blob, as <c>sha256:</c> and 64 hex digits; absent when it cannot be shown.</param>
/// <param name="Width">Its width in pixels as stored; 0 for an SVG drawing, which the desktop sizes when it cleans it.</param>
/// <param name="Height">Its height in pixels as stored; 0 for an SVG drawing.</param>
/// <param name="MediaType"><c>image/png</c>, <c>image/jpeg</c> or <c>image/svg+xml</c>: what the blob holds; absent when it cannot be shown.</param>
/// <param name="Problem">Why it is not shown, in one sentence (<see cref="AnswerPictureWords"/>); absent when it is.</param>
public sealed record AnswerImage(
    string Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Digest = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Width = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Height = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MediaType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null) : ModelEvent;

/// <summary>
/// An image the model returned itself (row D-P8-112), as its provider's adapter read it from the wire: a Gemini <c>inlineData</c> part of
/// an answer, or an OpenAI Responses image output. Never stored as it is: the Host takes its bytes into the blob store and puts an
/// <see cref="AnswerImage"/> in its place before the response is kept, so a response's stored events never hold pixels. A stream that
/// reaches the Kernel with one still in it is not well-formed.
/// </summary>
/// <param name="MediaType">The media type the provider named, such as <c>image/png</c>; the Host decides by the bytes.</param>
/// <param name="Base64">The image's bytes in base64, as the wire carried them.</param>
public sealed record ImageOutput(string MediaType, string Base64) : ModelEvent;

/// <summary>The response is complete.</summary>
/// <param name="Reason">Why it ended.</param>
public sealed record Stop(StopReason Reason) : ModelEvent;

/// <summary>The provider failed.</summary>
/// <param name="Class">The class of the failure, which decides whether it is retried.</param>
/// <param name="Code">The stable error code.</param>
/// <param name="RetryAfterMs">
/// The wait the provider's <c>Retry-After</c> named, in milliseconds, when a response that was not a success carried one
/// (plan revision 64, design notes C2). Written only when set, so a stored form without it keeps
/// its bytes.
/// </param>
/// <param name="Message">
/// What the provider said about the failure (audit 2026-12-02, P3): untrusted text from the network, passed through the
/// redactor, cut at <see cref="MaxMessageChars"/> characters, shown and never interpreted. The class and the code never depend
/// on it. Written only when set.
/// </param>
/// <param name="RequestId">
/// The provider's id of the failed request, from its <c>request-id</c> or <c>x-request-id</c> header or its body, at most
/// <see cref="MaxRequestIdChars"/> printable ASCII characters (P3); written only when set.
/// </param>
public sealed record Error(
    ErrorClass Class,
    string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RetryAfterMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequestId = null) : ModelEvent
{
    /// <summary>The most characters of a provider's message an error keeps.</summary>
    public const int MaxMessageChars = 512;

    /// <summary>The most characters of a request id an error keeps.</summary>
    public const int MaxRequestIdChars = 128;
}
