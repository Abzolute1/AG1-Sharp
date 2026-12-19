using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// One form of one message: the message the model is sent, or nothing when a rung removes it, with its size and
/// the canonical bytes it is stored as. A form that came from the journal is stored already; a form produced
/// now keeps its bytes until the journal has them.
/// </summary>
internal sealed class Projected
{
    private byte[]? _bytes;
    private (Sha256Digest Digest, int Bytes)? _encoded;

    /// <summary>A form as it is given, for a compile that remembers nothing.</summary>
    public Projected(ModelMessage? message)
    {
        Message = message;
        Units = UnitsOf(message);
    }

    private Projected(ModelMessage message, byte[]? bytes, (Sha256Digest Digest, int Bytes) encoded, bool stored)
        : this(message)
    {
        _bytes = bytes;
        _encoded = encoded;
        IsStored = stored;
    }

    /// <summary>The message; null when the rung removes it from the projection.</summary>
    public ModelMessage? Message { get; }

    /// <summary>The message's size in UTF-16 code units: what the token estimate is taken from.</summary>
    public int Units { get; }

    /// <summary>Whether the blob store holds the form's bytes under its digest.</summary>
    public bool IsStored { get; private set; }

    /// <summary>The digest and the length of the message's canonical JSON.</summary>
    public (Sha256Digest Digest, int Bytes) Encoded => _encoded ??= Fingerprint(Bytes());

    /// <summary>
    /// A form produced now, as the message that reading its stored bytes back gives. What is kept in memory and
    /// sent is then exactly what a restart loads, down to the spelling of a tool call's arguments.
    /// </summary>
    public static Projected Written(ModelMessage? message)
    {
        if (message is null)
        {
            return new Projected(null);
        }

        byte[] bytes = ModelCodec.EncodeMessage(message);
        return new Projected(ModelCodec.DecodeMessage(bytes), bytes, Fingerprint(bytes), stored: false);
    }

    /// <summary>
    /// A reduction may be superseded by another rung in the same pass. A plain text result is immutable and
    /// round-trips unchanged, so only encode it if it survives and needs a digest or a blob. Let the codec
    /// validate large results and normalize unpaired surrogates exactly as it does for every other form.
    /// </summary>
    public static Projected Reduced(ModelMessage? message) =>
        message switch
        {
            ToolResultMessage { Images: null, ToolCallId: { } id, Content: { } text } when Plain(id, text) => new Projected(message),
            AssistantMessage { Blocks: [TextBlock { Text: { } text } block] } when Plain(string.Empty, text) =>
                new Projected(new AssistantMessage([block])),
            _ => Written(message),
        };

    private static bool Plain(string id, string text) =>
        (long)id.Length + text.Length <= (CanonicalJson.MaxInputBytes - 256) / 6
        && !id.AsSpan().ContainsAnyInRange('\ud800', '\udfff')
        && !text.AsSpan().ContainsAnyInRange('\ud800', '\udfff');

    /// <summary>A form read back from the blob store.</summary>
    public static Projected Stored(ModelMessage message, Sha256Digest digest, int bytes) => new(message, bytes: null, (digest, bytes), stored: true);

    /// <summary>The digest and the length of the canonical JSON of <paramref name="message"/>; of nothing for no message.</summary>
    public static (Sha256Digest Digest, int Bytes) Encode(ModelMessage? message) =>
        Fingerprint(message is null ? [] : ModelCodec.EncodeMessage(message));

    private static (Sha256Digest Digest, int Bytes) Fingerprint(byte[] bytes) => (Sha256Digest.Compute(bytes), bytes.Length);

    /// <summary>The UTF-16 units of a message that the token estimate counts.</summary>
    public static int UnitsOf(ModelMessage? message) => message switch
    {
        UserMessage user => user.Text.Length + ImageUnits(user),
        TailMessage tail => tail.Text.Length,
        ToolResultMessage result => result.Content.Length + ImageUnits(result.Images),
        AssistantMessage assistant => assistant.Blocks.Sum(static block => block switch
        {
            TextBlock text => text.Text.Length,
            ThinkingBlock thinking => thinking.Text.Length,
            OpaqueBlock opaque => opaque.Json.Length,
            ToolCallBlock call => call.Id.Length + call.Name.Length + call.ArgumentsText.Length,
            _ => 0,
        }),
        _ => 0,
    };

    /// <summary>
    /// The units a message's images stand for where no wire is named (images of 2026-12-04): each image's tokens by Anthropic's rule, as
    /// many units as the budget's estimate turns back into those tokens.
    /// </summary>
    public static int ImageUnits(UserMessage user) => ImageUnits(user.Images);

    /// <summary>The units of <paramref name="images"/>, of a user's message or of a tool's result (row D-P8-106), by Anthropic's rule.</summary>
    public static int ImageUnits(IReadOnlyList<ImagePart>? images) =>
        images is { Count: > 0 } ? images.Sum(static image => ImageCost.Tokens(ImageWire.Anthropic, image) * ContextBudget.UnitsPerToken) : 0;

    /// <summary>The canonical bytes of the form, to store.</summary>
    public byte[] Bytes() => _bytes ??= Message is null ? [] : ModelCodec.EncodeMessage(Message);

    /// <summary>The blob store has the bytes now.</summary>
    public void MarkStored()
    {
        _ = Encoded;
        IsStored = true;
        _bytes = null;
    }
}
