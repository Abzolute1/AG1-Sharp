using System.Text.Json;
using Ag1.Domain.Providers;

namespace Ag1.Contracts.Model;

/// <summary>
/// Destinations the owner has enabled for this message. Native images require
/// a supported OpenAI Responses profile. A local renderer accepts no URLs or
/// credentials from the model. Nothing here is a standing session grant.
/// </summary>
/// <param name="Width">Requested local width in pixels.</param>
/// <param name="Height">Requested local height in pixels.</param>
/// <param name="LocalPort">The trusted loopback server, or null to disable the local tool.</param>
/// <param name="OpenAiModel">An explicitly enabled, billable image model, otherwise null.</param>
public sealed record ImageTool(int Width, int Height, int? LocalPort = null, string? OpenAiModel = null)
{
    /// <summary>Name of the local function whose destination only the owner can configure.</summary>
    public const string FunctionName = "generate_image";
    private const string Description = "Create one image and show it directly in the chat. Call this alone when the user wants a picture. "
        + "Use a detailed self-contained visual prompt with the subject, composition and appearance the user asked for. "
        + "Never include secrets, paths or unrelated context. Do not call for advice, code, prompts, descriptions, examples or discussion.";

    private const string Schema = """
        {"type":"object","properties":{"prompt":{"type":"string","description":"The visual description to render.","maxLength":4000}},"required":["prompt"],"additionalProperties":false}
        """;

    /// <summary>The same public schema is budgeted, recorded and sent. It carries no permission, endpoint or picture.</summary>
    public static ToolDefinition LocalFunction { get; } = new(FunctionName, Description, JsonElement.Parse(Schema));

    /// <summary>A single verified photo or generated image, revalidated by the Host before an edit.</summary>
    public ImagePart? Source { get; init; }

    private string? Directions { get; init; }

    /// <summary>Carry the owner's exact edit for this request only. The Host sets it after checking the typed message.</summary>
    public ImageTool WithDirections(string words) => this with { Directions = words };

    /// <summary>Retain the owner's constraints even when a local model's function arguments omit them.</summary>
    public string EditDescription(string description, int limit)
    {
        if (Source is null || Directions is not { Length: > 0 } words || string.Equals(description, words, StringComparison.Ordinal))
        {
            return description;
        }

        string combined = words + "\n\n" + description;
        return combined.Length <= limit ? combined : words;
    }

    /// <summary>The built-in Responses tool is only sent to the intended first-party endpoint.</summary>
    public bool NativeFor(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Protocol == ProviderProtocol.OpenAiResponses && !profile.Local && !profile.Private
            && string.Equals(profile.Origin, "https://api.openai.com", StringComparison.Ordinal)
            && OpenAiModel is "gpt-image-2" or "gpt-image-2.5-flare" or "gpt-image-2.5-sunburst";
    }

    /// <summary>Reuse a rendered reference for vision only on this computer. An ordinary remote chat has no such grant.</summary>
    public bool LocalPreviewFor(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Required && profile.Local && profile.BaseUrl.IsLoopback && Source is { Width: > 0 and <= ImageLimits.MaxSide, Height: > 0 and <= ImageLimits.MaxSide } photo
            && (long)photo.Width * photo.Height <= ImageLimits.MaxPixels && photo.Bytes().Length is > 0 and <= ImageLimits.MaxSentBytes;
    }

    /// <summary>Instructions for the local function. The Host and context planner use the same text.</summary>
    public static string LocalInstructions(bool edit) =>
        "\n\nUse generate_image exactly once. "
        + (edit ? "The tool edits the selected image. Describe just the changes requested. Preserve identity, face, pose, composition and all other details unless the user asks to change them. Do not invent details about the source. "
                : "Supply a complete description of the new picture the user requested. ")
        + "The tool displays the image. Do not invent a file, link or image in text.";

    /// <summary>Set by the Host from the current owner's direct request, never by the model.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Required { get; init; }
}
