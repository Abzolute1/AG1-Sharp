using System.Runtime.CompilerServices;
using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>
/// Keeps the pictures an answer shows when it is final (images out of 2026-12-05, rows D-P8-110 and D-P8-112). Every model draws with
/// code: it writes an SVG or a script of its writes a PNG, and names the file in its answer as a Markdown image. Just before the
/// answer's stop, each picture its text names is read from the session's folder as it is at that moment and kept by
/// <see cref="PictureKeeper"/>, and an <see cref="AnswerImage"/> for each goes into the response's events, which the Kernel stores with
/// the answer; so the transcript shows the same picture after a restart, and after the file changed or went. An image the model returned
/// itself (<see cref="ImageOutput"/>) is kept the moment it arrives and stands in the events in its place, so no stored response holds
/// pixels. What the model is sent back is its text alone: <see cref="AnswerImage"/> is not part of the assembled answer.
/// </summary>
internal sealed class ShownPictures(IModelProvider<ModelRequest, ModelEvent> inner, PictureKeeper keeper, Func<CancellationToken, Task<WorkspaceGrant?>> grant)
    : IModelProvider<ModelRequest, ModelEvent>
{
    /// <inheritdoc />
    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        int made = 0;
        bool carried = false;
        await foreach (ModelEvent one in inner.StreamAsync(request, profile, cancellationToken).ConfigureAwait(false))
        {
            if (one is TextDelta delta)
            {
                text.Append(delta.Text);
            }
            else if (one is ImageOutput output)
            {
                string key = AnswerPictures.ModelImage + (++made).ToString(System.Globalization.CultureInfo.InvariantCulture);
                yield return made > AnswerPictures.MostPerAnswer
                    ? new AnswerImage(key, Problem: AnswerPictureWords.TooMany)
                    : await KeepAsync(() => keeper.Base64Async(key, output.Base64, cancellationToken), key).ConfigureAwait(false);
                continue;
            }
            else if (one is AnswerImage)
            {
                // A replayed recording carries the pictures that were kept when it was made: they stand, and none are kept again.
                carried = true;
            }
            else if (one is Stop && text.Length > 0 && !carried)
            {
                foreach (AnswerImage image in await AnswerAsync(text.ToString(), cancellationToken).ConfigureAwait(false))
                {
                    yield return image;
                }
            }

            yield return one;
        }
    }

    /// <summary>The pictures <paramref name="answer"/> names, kept; none when it names none, or when keeping them failed outright.</summary>
    private async Task<IReadOnlyList<AnswerImage>> AnswerAsync(string answer, CancellationToken cancellationToken)
    {
        if (AnswerPictures.Find(answer) is not { Count: > 0 })
        {
            return [];
        }

        try
        {
            return await keeper.AnswerAsync(answer, await grant(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            // The answer stands without its pictures: the transcript says each was not kept, and the turn goes on.
            return [];
        }
    }

    /// <summary>A model's own image, kept; when keeping it failed outright, the sentence that says it could not be read.</summary>
    private static async Task<AnswerImage> KeepAsync(Func<Task<AnswerImage>> keep, string key)
    {
        try
        {
            return await keep().ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.Unreadable);
        }
    }
}
