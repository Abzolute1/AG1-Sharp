using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

public sealed partial class ConversationViewModel
{
    /// <summary>The reader associated with this chat's own pictures.</summary>
    public ImageReader? ChatImages => Transcript.Results?.Images;

    /// <summary>Whether the owner is waiting for an image rather than a language-model reply.</summary>
    [ObservableProperty]
    public partial bool IsRenderingImage { get; private set; }

    /// <summary>
    /// Reserve the same send slot and owner bubble as a text turn. An image stays bound to this chat
    /// during navigation. It can never enter the queue, steer a model or be replayed after reconnect.
    /// </summary>
    public async Task<ImageCanvasBody> RenderImageAsync(ImageRenderBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.SessionId is { } requested && requested != _sessionId)
        {
            throw new InvalidOperationException("Reopen the chat where you started this image.");
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (IsRunning || Interlocked.CompareExchange(ref _sending, stop, null) is not null)
        {
            throw new InvalidOperationException("Wait for the current reply or stop it before making an image.");
        }

        bool saved = false;
        try
        {
            _batch.Then(() => IsRenderingImage = true);
            BeginSend(request.Prompt, pends: true);
            ImageCanvasBody canvas = await new ImageEditorClient(_connection)
                .RenderAsync(request with { SessionId = _sessionId }, stop.Token).ConfigureAwait(false);
            saved = canvas.SavedTurn is not null;
            return canvas;
        }
        finally
        {
            Interlocked.Exchange(ref _sending, null);
            if (!_life.IsCancellationRequested)
            {
                _batch.Then(() =>
                {
                    IsRenderingImage = false;
                    IsSending = false;
                    IsRunning = Transcript.Open is not null;
                    if (!saved)
                    {
                        Transcript.Pending.Withdraw(request.Prompt);
                    }
                });
                Reread(all: true);
            }
        }
    }
}
