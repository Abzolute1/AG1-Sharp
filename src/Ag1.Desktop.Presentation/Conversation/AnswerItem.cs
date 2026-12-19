using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One answer of the model, as <c>conversation.read</c> gave it (plan revision 73, C13): its text, its thinking, the
/// tools it called, and its token rate from the values the Host recorded. Nothing here is the desktop's own.
/// </summary>
/// <param name="TurnId">The turn it belongs to.</param>
/// <param name="Request">The number of the request it answers.</param>
/// <param name="Text">The text for the user.</param>
/// <param name="TextTruncated">Whether the Host cut the text.</param>
/// <param name="Thinking">The model's reasoning, or empty.</param>
/// <param name="ThinkingTruncated">Whether the Host cut the reasoning.</param>
/// <param name="Tools">The tools it called, in order.</param>
/// <param name="OutputTokens">The output tokens the provider counted.</param>
/// <param name="ElapsedMs">From its request to its response, by the journal's times.</param>
/// <param name="Calls">Its tool calls with what became of each (C17); null from a Host before it.</param>
/// <param name="Timing">The server's own figures for its request (C18); null when its provider reported none.</param>
/// <param name="Images">The pictures the Host kept for it (images out of 2026-12-05, D-P8-110); null when it shows none.</param>
public sealed record AnswerItem(string TurnId, int Request, string Text, bool TextTruncated, string Thinking, bool ThinkingTruncated, IReadOnlyList<string> Tools, int OutputTokens, long ElapsedMs, IReadOnlyList<ToolCallItem>? Calls = null, ServerTiming? Timing = null, IReadOnlyList<Ag1.Contracts.Ipc.ConversationImageBody>? Images = null)
{
    /// <summary>Owner text recorded after this response and its calls, before the following request.</summary>
    public string? Steering { get; init; }

    /// <summary>The calls to show: the Host's, or for a Host before C17 the tools by name.</summary>
    public IReadOnlyList<ToolCallItem> CallItems => Calls ?? [.. Tools.Select((tool, index) => new ToolCallItem(TurnId, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Request}-{index}"), tool, string.Empty, string.Empty, string.Empty, null))];

    /// <summary>The first words of the reasoning, on one line, for its closed header (C17).</summary>
    public string ThinkingPreview
    {
        get
        {
            string line = string.Join(' ', Thinking.Split((char[])['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return line.Length <= 96 ? line : line[..96].TrimEnd() + "…";
        }
    }

    /// <summary>Whether there is text to show, or a note that it was cut.</summary>
    public bool HasText => Text.Length > 0;

    /// <summary>An image result can be the entire answer. Markdown and tool pictures stay with their own content.</summary>
    internal bool HasBody => HasText || Images?.Any(static image => image.Target.StartsWith(Contracts.Model.AnswerPictures.ModelImage, StringComparison.Ordinal)) == true;

    /// <summary>Whether there is reasoning to offer.</summary>
    public bool HasThinking => Thinking.Length > 0 || ThinkingTruncated;

    /// <summary>Whether it called tools.</summary>
    public bool HasTools => Tools.Count > 0;

    /// <summary>The tools it called, as one line.</summary>
    public string ToolsLine => "Tools: " + string.Join(", ", Tools);

    /// <summary>
    /// Whether a token rate is shown: under an answer with text, when the Host recorded a time between request and
    /// response. A step that only called tools shows none, so a turn of many steps stays quiet.
    /// </summary>
    public bool HasRate => ElapsedMs > 0 && HasText;

    /// <summary>Its speed, as <see cref="RateText.Of"/> says it.</summary>
    public string Rate => HasRate ? RateText.Of([this]) : string.Empty;

    /// <summary>Said where the Host cut the text or the reasoning.</summary>
    public string CutNote => TextTruncated || ThinkingTruncated ? "The background service sent this answer cut short: it is longer than one read carries." : string.Empty;

    /// <summary>Whether the cut note shows.</summary>
    public bool IsCut => TextTruncated || ThinkingTruncated;

    /// <summary>The automation id of the answer's text.</summary>
    public string TextId => $"conversation.answer.{TurnId}.{Request}";

    /// <summary>The automation id of its reasoning's expander.</summary>
    public string ThinkingId => $"conversation.thinking.{TurnId}.{Request}";

    /// <summary>The accessible name of its reasoning's expander.</summary>
    public string ThinkingName => string.Create(CultureInfo.CurrentCulture, $"The model's thinking for answer {Request}");
}
