using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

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

    public static ImageTool? ForMessage(bool owner, PromptSendBody message)
    {
        if (message.Images is not { } tool)
        {
            return null;
        }

        if (!owner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "Image generation is available only to the owner of this chat.");
        }

        if (message.Attachments is { Count: > 0 } || message.Offer is not null)
        {
            return null;
        }

        ImagePurpose purpose = ImageIntent.Read(message.Prompt);
        if (purpose is not (ImagePurpose.AskModel or ImagePurpose.Create))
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

        return tool with { Required = purpose == ImagePurpose.Create };
    }

    public static ModelRequest OfferLocal(ModelRequest request, bool required)
    {
        if (request.Tools.Any(static tool => string.Equals(tool.Name, Name, StringComparison.Ordinal)))
        {
            throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "Another tool uses the local image tool's name. Check your enabled tools in Settings.");
        }

        // The local endpoint is a Host capability. The model receives just one string parameter.
        return request.WithImages(null) with
        {
            Tools = required ? [Tool] : [.. request.Tools, Tool],
            System = required ? request.System + "\n\nFor this picture request use generate_image exactly once. "
                + "Supply the complete visual description. The tool displays the image, so do not invent a file, a link or an image in text." : request.System,
        };
    }

    public static ImageRenderBody LocalRequest(ImageTool tool, string prompt) =>
        new(ImageStudio.Local, prompt, tool.Width, tool.Height, Port: tool.LocalPort);
}
