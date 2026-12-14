using System.Text;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What of a decision card the answer just above it already says (the coordinator's correction of 2026-12-10). A card follows only an
/// answer that ends in a question, so its question is that question again more often than not, and a model may copy the answer into the
/// explanation however it is asked not to. The card leaves out what repeats: its question when it is the answer's closing sentence, and its
/// explanation when the end of the answer holds it word for word. A card of buttons alone is fine.
/// </summary>
internal static class OfferEcho
{
    /// <summary>How much of the answer's end an explanation is compared with: as much as the request that made it was given.</summary>
    private const int TailChars = 1_500;

    /// <summary>The shortest paragraph that counts as one an explanation copies when the explanation is little more than it.</summary>
    private const int ParagraphFloor = 20;

    private static readonly char[] SentenceEnds = ['.', '!', '?', '。', '！', '？', '؟'];

    /// <summary>
    /// Whether <paramref name="question"/> is the answer's last sentence again: the same after trimming, runs of white space made one space,
    /// case ignored and the closing punctuation left off.
    /// </summary>
    public static bool RepeatsQuestion(string answer, string question)
    {
        string asked = Plain(question);
        return asked.Length > 0 && string.Equals(asked, Plain(LastSentence(answer)), StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="explanation"/> is a copy of the end of the answer: with case, punctuation and runs of white space set aside, the
    /// answer's last <see cref="TailChars"/> characters hold it, or it is one of their paragraphs with at most a fifth more.
    /// </summary>
    public static bool RepeatsExplanation(string answer, string explanation)
    {
        string told = Words(explanation);
        if (told.Length == 0)
        {
            return true;
        }

        string tail = answer.Length > TailChars ? answer[^TailChars..] : answer;
        if ((" " + Words(tail) + " ").Contains(" " + told + " ", StringComparison.Ordinal))
        {
            return true;
        }

        return tail.Split('\n').Select(Words).Any(paragraph => paragraph.Length >= ParagraphFloor && (" " + told + " ").Contains(" " + paragraph + " ", StringComparison.Ordinal) && paragraph.Length * 5 >= told.Length * 4);
    }

    /// <summary>The last sentence of the answer's last line that holds text.</summary>
    internal static string LastSentence(string answer)
    {
        string text = answer.TrimEnd();
        int line = text.LastIndexOf('\n');
        string last = line < 0 ? text : text[(line + 1)..];
        string body = last.TrimEnd().TrimEnd(SentenceEnds).TrimEnd('*', '_', ')', ']', '"', '\'', '”', '’', '»').TrimEnd(SentenceEnds);
        int end = -1;
        for (int index = body.Length - 1; index > 0; index--)
        {
            if (Array.IndexOf(SentenceEnds, body[index - 1]) >= 0 && char.IsWhiteSpace(body[index]))
            {
                end = index;
                break;
            }
        }

        return end < 0 ? last.Trim() : last[end..].Trim();
    }

    /// <summary>Trimmed, runs of white space made one space, lower case, and the closing punctuation and marks left off.</summary>
    private static string Plain(string text)
    {
        string collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        return collapsed.TrimEnd(['.', '!', '?', ';', ':', '…', '。', '！', '？', '؟', '*', '_', ')', ']', '"', '\'', '”', '’', '»', ' ']).TrimStart('*', '_', '"', '“', '‘', '\'', '«');
    }

    /// <summary>Only the letters and digits, lower case, each run of them one word, the words one space apart.</summary>
    private static string Words(string text)
    {
        var words = new StringBuilder(text.Length);
        foreach (char one in text)
        {
            if (char.IsLetterOrDigit(one))
            {
                words.Append(char.ToLowerInvariant(one));
            }
            else if (words.Length > 0 && words[^1] != ' ')
            {
                words.Append(' ');
            }
        }

        return words.ToString().TrimEnd();
    }
}
