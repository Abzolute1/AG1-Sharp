using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The model's reasoning (C17; v11: a quiet collapsible; row D-P8-117: a fold; row D-P8-123: a window while it arrives). While it
/// arrives, it is its header and the window of its newest lines (<see cref="ThinkingWindow"/>), or, collapsed, one line of its latest
/// words; a click on its header changes between the two. Once the model moved on it says "Thought" and, folded, its first words; a click
/// unfolds its whole text in the transcript's own flow. A new block starts as the owner last left one in each state
/// (<see cref="ThinkingFold"/>). While the turn's running line would only say that the model thinks, this block's header says it instead (<see cref="LeadSince"/>),
/// so that one place says it. Chunks are appended, never the whole text set again, so that a view adds only what is new.
/// </summary>
public sealed partial class ThinkingBlock : TranscriptBlock
{
    private const int PreviewLength = 96;

    /// <summary>The most characters of the folded block's line of latest words.</summary>
    internal const int LatestLength = 100;

    private readonly StringBuilder _text = new();
    private readonly ThinkingFold _fold;

    internal ThinkingBlock(string turnId, string key, ThinkingFold? fold = null)
        : base(turnId, key)
    {
        _fold = fold ?? new ThinkingFold();
        IsExpanded = _fold.Open;
        IsWindowed = _fold.Window;
    }

    /// <summary>Raised after the text changed: with the chunk appended, or with null when it was replaced.</summary>
    public event EventHandler<TextAppendedEventArgs>? TextChanged;

    /// <summary>The reasoning so far.</summary>
    public string Text => _text.ToString();

    /// <summary>Whether it is still arriving.</summary>
    [ObservableProperty]
    public partial bool IsArriving { get; private set; }

    /// <summary>Whether the whole text shows once it has ended.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>Whether the window of its newest lines shows while it arrives, rather than its newest line.</summary>
    [ObservableProperty]
    public partial bool IsWindowed { get; private set; }

    /// <summary>Whether its header says it is open: the window while it arrives, the whole text once it has ended.</summary>
    public bool IsOpen => IsArriving ? IsWindowed : IsExpanded;

    /// <summary>How long the reasoning is so far, in characters.</summary>
    public int Length => _text.Length;

    /// <summary>Its first words, on one line, for its closed header.</summary>
    [ObservableProperty]
    public partial string Preview { get; private set; } = string.Empty;

    /// <summary>Its latest words, on one line, for the folded block while it arrives.</summary>
    [ObservableProperty]
    public partial string Latest { get; private set; } = string.Empty;

    /// <summary>
    /// When its turn started, while its header is the turn's running indicator (the mark, "Thinking" and the turn's time, which counts on
    /// from the running line's without a jump); null while the running line says what happens.
    /// </summary>
    [ObservableProperty]
    public partial DateTimeOffset? LeadSince { get; private set; }

    /// <summary>
    /// Whether its header is in the transcript's view, as its view last saw: an unfolded reasoning followed to its end has its header above
    /// the view, and then the running line says that the model thinks. True until a view says otherwise.
    /// </summary>
    [ObservableProperty]
    public partial bool HeaderInView { get; private set; } = true;

    /// <summary>The automation id of its header.</summary>
    [ObservableProperty]
    public partial string AutomationId { get; private set; } = string.Empty;

    /// <summary>The accessible name of its header.</summary>
    [ObservableProperty]
    public partial string AutomationName { get; private set; } = "The model's thinking";

    /// <summary>
    /// The reader changes it from its header: while it arrives, between the window and the newest line; once it has ended, between folded
    /// and its whole text. It stays as they left it, and the next new block starts so.
    /// </summary>
    public void Toggle()
    {
        if (IsArriving)
        {
            IsWindowed = !IsWindowed;
            _fold.Window = IsWindowed;
            return;
        }

        IsExpanded = !IsExpanded;
        _fold.Open = IsExpanded;
    }

    /// <summary>The reasoning from <paramref name="start"/> to its end: the window reads only its tail, never the whole text again.</summary>
    public string From(int start)
    {
        int from = Math.Clamp(start, 0, _text.Length);
        return _text.ToString(from, _text.Length - from);
    }

    /// <summary>Its view saw its header come into the transcript's view, or leave it.</summary>
    public void Seen(bool inView) => HeaderInView = inView;

    internal void Append(string text)
    {
        _text.Append(text);
        IsArriving = true;
        Previewed();
        TextChanged?.Invoke(this, new TextAppendedEventArgs(text));
    }

    /// <summary>Shows the Host's words for request <paramref name="request"/>, appended where they go on from what is shown.</summary>
    internal void Show(string text, int request, bool arriving)
    {
        if (text.Length >= _text.Length && text.AsSpan(0, _text.Length).SequenceEqual(_text.ToString()))
        {
            if (text.Length > _text.Length)
            {
                Append(text[_text.Length..]);
            }
        }
        else
        {
            _text.Clear();
            _text.Append(text);
            Previewed();
            TextChanged?.Invoke(this, new TextAppendedEventArgs(null));
        }

        IsArriving = arriving;
        if (request > 0)
        {
            AutomationId = string.Create(CultureInfo.InvariantCulture, $"conversation.thinking.{TurnId}.{request}");
            AutomationName = string.Create(CultureInfo.CurrentCulture, $"The model's thinking for answer {request}");
        }
    }

    internal void Settle() => IsArriving = false;

    /// <summary>Its header is the turn's running indicator from the turn's start <paramref name="since"/>, or, with null, no longer.</summary>
    internal void Lead(DateTimeOffset? since) => LeadSince = IsArriving ? since : null;

    internal void Live(int ordinal)
    {
        AutomationId = string.Create(CultureInfo.InvariantCulture, $"conversation.thinking.{TurnId}.live{ordinal}");
        AutomationName = "The model's thinking";
    }

    partial void OnIsArrivingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsOpen));
        if (!value)
        {
            LeadSince = null;
        }
    }

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(IsOpen));

    partial void OnIsWindowedChanged(bool value) => OnPropertyChanged(nameof(IsOpen));

    private void Previewed()
    {
        int length = Math.Min(_text.Length, PreviewLength * 2);
        string line = OneLine(_text.ToString(0, length));
        Preview = line.Length <= PreviewLength ? line : line[..PreviewLength].TrimEnd() + "…";

        // The latest words: the end of the text on one line, from a word's start, marked as cut when anything came before.
        int from = Math.Max(0, _text.Length - (LatestLength * 2));
        string tail = OneLine(_text.ToString(from, _text.Length - from));
        bool cut = from > 0 || tail.Length > LatestLength;
        if (tail.Length > LatestLength)
        {
            tail = tail[^LatestLength..];
        }

        if (cut && tail.IndexOf(' ', StringComparison.Ordinal) is var space and >= 0 && space < tail.Length - 1)
        {
            tail = tail[(space + 1)..];
        }

        Latest = cut && tail.Length > 0 ? "…" + tail : tail;
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split((char[])['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
