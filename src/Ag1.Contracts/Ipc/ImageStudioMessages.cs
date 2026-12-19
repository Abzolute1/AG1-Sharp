using System.Text.Json.Serialization;
using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>Limits for still images in the editor. The encoded image, preview or selection share a bounded IPC frame.</summary>
public static class ImageStudio
{
    /// <summary>A chosen original has the same limit as a photo attached to a chat.</summary>
    public const int MaxImportBytes = (int)Model.ImageLimits.MaxSourceBytes;

    /// <summary>Half an original still fits a single frame after base64 encoding.</summary>
    public const int MaxPartBytes = MaxImportBytes / 2;

    /// <summary>Limit for an encoded working canvas, provider result or selection, in bytes.</summary>
    public const int MaxFileBytes = 8 * 1024 * 1024;

    /// <summary>Longest side of a canvas, in pixels.</summary>
    public const int MaxSide = 1536;

    /// <summary>Maximum pixels in a canvas, independently of the length of a side.</summary>
    public const int MaxPixels = 1536 * 1024;

    /// <summary>Longest side of the copy the desktop draws.</summary>
    public const int PreviewSide = 768;

    /// <summary>Prompt limit in UTF-16 code units.</summary>
    public const int MaxPrompt = 4000;

    /// <summary>Stable Diffusion WebUI API on the IPv4 loopback interface.</summary>
    public const string Local = "webui";

    /// <summary>The OpenAI Images API with a key saved under OpenAI.</summary>
    public const string OpenAi = "openai";
}

/// <summary>One explicitly selected file, decoded locally. The host receives no path.</summary>
public sealed record ImagePrepareBody(ReadOnlyMemory<byte> File)
{
    /// <summary>For a large original, pairs two halves on the same owner connection. Never sent outside the PC.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Transfer { get; init; }
}

/// <summary>
/// A single owner action. Local uses a loopback port and the loaded checkpoint. OpenAI requires its own model ID and
/// explicit consent for this request. An edit supplies a photograph or a canvas PNG. A painted PNG has one byte per pixel, 255 to replace
/// or zero to keep. A missing mask edits the entire canvas.
/// </summary>
public sealed record ImageRenderBody(
    string Service,
    string Prompt,
    int Width,
    int Height,
    int? Port = null,
    string? Model = null,
    bool? SendToOpenAi = null,
    ReadOnlyMemory<byte>? Source = null,
    ReadOnlyMemory<byte>? Mask = null)
{
    /// <summary>The conversation to receive the resulting PNG. Omitted by standalone clients.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SessionId? SessionId { get; init; }

    /// <summary>For a conversational correction after reopening the chat, the verified source visible at send time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Domain.Primitives.Sha256Digest? Previous { get; init; }
}

/// <summary>A clean PNG for saving or iterating, plus a bounded premultiplied BGRA preview for the desktop to paint.</summary>
public sealed record ImageCanvasBody(int Width, int Height, ReadOnlyMemory<byte> Png, int PreviewWidth, int PreviewHeight, ReadOnlyMemory<byte> Pixels, bool Resized)
{
    /// <summary>Present after the image is durably recorded in the selected conversation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TurnId? SavedTurn { get; init; }
}
