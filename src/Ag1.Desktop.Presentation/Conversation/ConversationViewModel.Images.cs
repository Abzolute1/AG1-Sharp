using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

public sealed partial class ConversationViewModel
{
    /// <summary>The reader associated with this chat's own pictures.</summary>
    public ImageReader? ChatImages => Transcript.Results?.Images;

    internal Contracts.Model.ImagePart? RecentPicture() =>
        ChatPictureTurn.Recent(Turns.TakeLast(ChatPictureTurn.Limit).Reverse().Select(static turn =>
            new ChatPictureTurn(turn is { Outcome: Contracts.Events.TurnOutcome.EndTurn, GoalTurn: null, UnderGoal: false, PromptTruncated: false, Answers.Count: > 0 },
                turn.Prompt, turn.UploadedImage, turn.Answers is [.., var answer] ? answer.Images : null)));

    /// <summary>Whether the owner is waiting for an image rather than a language-model reply.</summary>
    [ObservableProperty]
    public partial bool IsRenderingImage { get; private set; }

    /// <summary>
    /// Reserve the same send slot and owner bubble as a text turn. An image stays bound to this chat
    /// during navigation. It can never enter the queue, steer a model or be replayed after reconnect.
    /// </summary>
    public async Task<ImageCanvasBody> RenderImageAsync(ImageRenderBody request, CancellationToken cancellationToken, bool resumePicture = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.SessionId is { } requested && requested != _sessionId)
        {
            throw new InvalidOperationException("Reopen the chat where you started this image.");
        }

        if (resumePicture && request is { Source: null, Mask: null, Previous: null })
        {
            var previous = RecentPicture();
            if (Domain.Providers.ImageIntent.Read(request.Prompt, hasSource: previous is not null) == Domain.Providers.ImagePurpose.Edit)
            {
                request = request with { Previous = previous?.Digest ?? throw new InvalidOperationException("Attach a photo or choose Edit under a picture first.") };
            }
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (IsRunning || Interlocked.CompareExchange(ref _sending, stop, null) is not null)
        {
            throw new InvalidOperationException("Wait for the current reply or stop it before making an image.");
        }

        bool saved = false;
        try
        {
            BeginSend(request.Prompt, pends: true);
            _batch.Then(() =>
            {
                IsRenderingImage = true;
                Transcript.Pending.Rendering(request.Prompt, request.Source is not null || request.Previous is not null);
            });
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
                    Transcript.Pending.Rendered();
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
