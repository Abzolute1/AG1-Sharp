using Ag1.Contracts.Model;

namespace Ag1.Providers;

/// <summary>
/// The pictures of tool results on a wire whose results carry text alone (plan revision 183, row D-P8-106): the OpenAI-compatible wire, the
/// Responses wire and Gemini. Each run of results that holds pictures is followed by one message of the user's role that carries them, its
/// words the harness's own saying which calls they came from and that they are untrusted; the results keep their text. A picture whose bytes
/// were not filled, for a model that cannot see, is said in its result's text instead, so it is never dropped in silence.
/// </summary>
internal static class ToolPictures
{
    /// <summary><paramref name="messages"/> with the pictures of their results moved after each run of results; the same list when none has any.</summary>
    public static IReadOnlyList<ModelMessage> Spread(IReadOnlyList<ModelMessage> messages)
    {
        if (!messages.Any(static message => message is ToolResultMessage { Images.Count: > 0 }))
        {
            return messages;
        }

        var spread = new List<ModelMessage>(messages.Count + 2);
        var shown = new List<ImagePart>();
        var calls = new List<string>();
        for (int index = 0; index < messages.Count; index++)
        {
            ModelMessage message = messages[index];
            if (message is ToolResultMessage { Images: { Count: > 0 } images } result)
            {
                List<ImagePart> filled = [.. images.Where(static image => !image.Bytes().IsEmpty)];
                string blind = string.Concat(images.Where(static image => image.Bytes().IsEmpty).Select(static image => "\n" + ImageWords.PicturePlaceholder(image)));
                spread.Add(result with { Content = result.Content + blind, Images = null });
                shown.AddRange(filled);
                if (filled.Count > 0)
                {
                    calls.Add(result.ToolCallId);
                }
            }
            else
            {
                spread.Add(message);
            }

            bool runEnds = index == messages.Count - 1 || messages[index + 1] is not ToolResultMessage;
            if (message is ToolResultMessage && runEnds && shown.Count > 0)
            {
                spread.Add(new UserMessage(ImageWords.PicturesFollow(calls), [.. shown]));
                shown.Clear();
                calls.Clear();
            }
        }

        return spread;
    }
}
