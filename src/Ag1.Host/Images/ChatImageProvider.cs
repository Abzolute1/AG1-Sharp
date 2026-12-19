using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>
/// The selected chat model receives one image capability, either its own Responses tool or
/// a local function. The latter cannot select a server, open a file or use an API key. Results
/// enter the ordinary image-output stream, where ShownPictures stores the bytes before recording.
/// </summary>
internal sealed class ChatImageProvider(IModelProvider<ModelRequest, ModelEvent> inner, StudioService studio)
    : IModelProvider<ModelRequest, ModelEvent>
{
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
    {
        if (request.ImageToolForTurn() is not { } tool)
        {
            return inner.StreamAsync(request, profile, cancellationToken);
        }

        bool native = tool.NativeFor(profile);
        if (native)
        {
            studio.CheckImageCharges();
        }
        else if (tool.LocalPort is null)
        {
            if (tool.Required)
            {
                throw new ProviderException(ErrorCodes.MethodUnavailable, "This chat model has no enabled image generator. Set up an image model in Settings, then Local models.");
            }

            return inner.StreamAsync(request.WithImages(null), profile, cancellationToken);
        }

        request = ChatImageTool.Focus(request, profile, tool);
        return WithImagesAsync(native ? request : ChatImageTool.OfferLocal(request, tool.Required), profile, tool, native, cancellationToken);
    }

    private async IAsyncEnumerable<ModelEvent> WithImagesAsync(
        ModelRequest request,
        ProviderProfile profile,
        ImageTool tool,
        bool native,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var answer = new ChatImageAnswer();
        await foreach (ModelEvent item in inner.StreamAsync(request, profile, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (!answer.Hold(item))
            {
                yield return item;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (answer.Failed)
        {
            yield break;
        }

        Stop end = answer.End ?? throw new ProviderException();
        if (end.Reason != StopReason.Refusal && !native && answer.Called)
        {
            string prompt = answer.Prompt();
            yield return new ImageRendering();
            Contracts.Ipc.ImageCanvasBody canvas = await studio.RenderAsync(ChatImageTool.LocalRequest(tool, prompt), cancellationToken).ConfigureAwait(false);
            yield return new ImageOutput("image/png", Convert.ToBase64String(canvas.Png.Span));
            yield return new Stop(StopReason.EndTurn);
            yield break;
        }

        if (end.Reason != StopReason.Refusal && tool.Required && !answer.HasImage)
        {
            throw new ProviderException(ErrorCodes.ProviderResponseMalformed, native
                ? "The provider returned no image. Check your account before trying again. AG1 did not retry."
                : "The chat model did not call the image tool. Choose Local image in the model menu to send your prompt directly.");
        }

        foreach (ModelEvent item in answer.Pending)
        {
            if (end.Reason != StopReason.Refusal || item is TextDelta)
            {
                yield return item;
            }
        }

        yield return end;
    }
}
