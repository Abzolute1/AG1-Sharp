using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Host.Images;

/// <summary>Only a foreground message on the desktop owner's connection can offer an image tool.</summary>
internal static class ChatImageTool
{
    public const string Name = "generate_image";
    private const string Description = "Create one image and show it directly in the chat. Call this alone when the user wants a picture. "
        + "Use a detailed self-contained visual prompt with the subject, composition and appearance the user asked for. "
        + "Never include secrets, paths or unrelated context. Do not call for advice, code, prompts, descriptions, examples or discussion.";

    private const string Schema = """
        {"type":"object","properties":{"prompt":{"type":"string","description":"The visual description to render.","maxLength":4000}},"required":["prompt"],"additionalProperties":false}
        """;

    private static readonly ToolDefinition Tool = new(Name, Description, JsonElement.Parse(Schema));

    public static ImageTool? ForMessage(bool owner, PromptSendBody message, ImagePart? attached = null)
    {
        if (message.Images is not { } tool)
        {
            return null;
        }

        if (!owner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "Image generation is available only to the owner of this chat.");
        }

        if (message.Offer is not null || message.Attachments is { Count: > 0 } && attached is null)
        {
            return null;
        }

        if (ChatImageSource.ForMessage(tool, message.Prompt, message.Attachments?.Count ?? 0) is not { } permission)
        {
            return null;
        }

        if (tool.LocalPort is not null)
        {
            _ = StudioWire.Origin(LocalRequest(tool, "Validate local settings"));
        }

        if (tool.OpenAiModel is not (null or "gpt-image-2.5-sunburst" or "gpt-image-2.5-flare" or "gpt-image-2"))
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "Choose an available image model in Settings.");
        }

        if (tool.LocalPort is null && tool.OpenAiModel is null)
        {
            return null;
        }

        ImageTool selected = attached is null ? permission : permission with { Source = attached };
        return selected.Source is not null ? selected.WithDirections(message.Prompt) : selected;
    }

    public static ModelRequest OfferLocal(ModelRequest request, bool required)
    {
        if (request.Tools.Any(static tool => string.Equals(tool.Name, Name, StringComparison.Ordinal)))
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "Another tool uses the local image tool's name. Check your enabled tools in Settings.");
        }

        // The local endpoint is a Host capability. The model receives just one string parameter.
        if (!required)
        {
            return request.WithImages(null) with { Tools = [.. request.Tools, Tool] };
        }

        return request.WithRequiredFunction(Tool) with
        {
            System = request.System + (request.ImageToolForTurn()?.Source is null
                ? "\n\nFor this picture request use generate_image exactly once. "
                : "\n\nThe tool will edit the supplied image in this chat. Use generate_image exactly once. Change only what the user requested. Preserve identity, face, pose, composition and details elsewhere unless the user asks to change them. ")
                + "Supply the complete visual description. The tool displays the image, so do not invent a file, a link or an image in text.",
        };
    }

    public static ImageRenderBody LocalRequest(ImageTool tool, string prompt) =>
        new(ImageStudio.Local, tool.EditDescription(prompt, ImageStudio.MaxPrompt), tool.Width, tool.Height, Port: tool.LocalPort, Source: tool.Source?.Bytes());
}
