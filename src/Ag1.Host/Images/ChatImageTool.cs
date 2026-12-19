using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>Only a foreground message on the desktop owner's connection can offer an image tool.</summary>
internal static class ChatImageTool
{
    public const string Name = ImageTool.FunctionName;
    private static ToolDefinition Tool => ImageTool.LocalFunction;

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

    /// <summary>
    /// The renderer works on one checked picture. Keep only that picture in the live vision request.
    /// Existing chat history and the user's original attachment records remain unchanged.
    /// </summary>
    public static ModelRequest Focus(ModelRequest request, ProviderProfile profile, ImageTool tool)
    {
        if (!tool.Required)
        {
            return request;
        }

        ModelMessage[] messages = [.. request.Messages];
        int last = Array.FindLastIndex(messages, static item => item is UserMessage);
        for (int i = 0; i < messages.Length; i++)
        {
            if (messages[i] is UserMessage user)
            {
                ImagePart? selected = null;
                if (i == last && tool.Source is { } source)
                {
                    // A new attachment already belongs to the selected chat provider. A prior result
                    // stays local, unless the owner chose native editing, handled by its own wire.
                    selected = user.Images is [var uploaded] && uploaded.Digest == source.Digest ? uploaded
                        : tool.LocalPreviewFor(profile) ? source.Filled(default) : null;
                }

                messages[i] = user with { Images = selected is null ? null : [selected] };
            }
            else if (messages[i] is ToolResultMessage { Images.Count: > 0 } result)
            {
                messages[i] = result with { Images = null };
            }
        }

        return request with { Messages = messages };
    }

    public static ModelRequest OfferLocal(ModelRequest request, bool required)
    {
        bool planned = required && request.Tools is [var single] && ReferenceEquals(single, Tool);
        if (!planned && request.Tools.Any(static tool => string.Equals(tool.Name, Name, StringComparison.Ordinal)))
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
            System = request.System + ImageTool.LocalInstructions(request.ImageToolForTurn()?.Source is not null),
        };
    }

    public static ImageRenderBody LocalRequest(ImageTool tool, string prompt) =>
        new(ImageStudio.Local, tool.EditDescription(prompt, ImageStudio.MaxPrompt), tool.Width, tool.Height, Port: tool.LocalPort, Source: tool.Source?.Bytes());
}
