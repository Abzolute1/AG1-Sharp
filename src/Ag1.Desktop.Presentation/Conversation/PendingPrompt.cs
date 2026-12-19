namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The owner's message as it leaves, before the Host has a record of it (the owner, 2026-12-13: "my bubble should appear inside that chat
/// in milliseconds even if the model hasn't reacted to it yet"): one bubble at the transcript's end, after every turn and before the
/// notice. The first turn that appears after it was sent takes its place: its own prompt block is made with these words and put where
/// this one was, with no fade, so the bubble neither doubles nor blinks; the Host's words then change that block in place. A message
/// the Host did not take is withdrawn.
/// </summary>
public sealed class PendingPrompt
{
    /// <summary>The turn id the early bubble is shown under until a turn of the Host's takes it.</summary>
    public const string TurnId = "pending";

    private readonly TranscriptViewModel _transcript;
    private long _after;
    private volatile bool _taken;

    private readonly TimeProvider _time;
    private StatusBlock? _image;

    internal PendingPrompt(TranscriptViewModel transcript, TimeProvider time) => (_transcript, _time) = (transcript, time);

    /// <summary>The early bubble while it shows; null otherwise.</summary>
    public PromptBlock? Block { get; private set; }

    /// <summary>The words of the message it shows, as sent; null when none shows.</summary>
    public string? Text { get; private set; }

    /// <summary>Whether a turn of the Host's took the last message shown here: from then on, the Host has it.</summary>
    public bool Taken => _taken;

    /// <summary>A message leaves for the Host: until a turn takes it, it is not taken. Any thread.</summary>
    internal void Leaves() => _taken = false;

    /// <summary>The owner's early bubble and any image activity below it.</summary>
    internal int Count => Block is null ? 0 : _image is null ? 1 : 2;

    /// <summary>Direct image models have no assistant turn in the journal until the picture is saved.</summary>
    internal void Rendering(string text, bool editing)
    {
        if (Block is null || _image is not null || !string.Equals(text, Text, StringComparison.Ordinal))
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        _image = new StatusBlock(TurnId);
        _image.Show(LiveLine.Image(editing), now, now, now);
        _transcript.Blocks.Insert(_transcript.Blocks.Count - (_transcript.HasNotice ? 1 : 0), _image);
    }

    internal void Rendered()
    {
        if (_image is { } image)
        {
            _image = null;
            _transcript.Blocks.Remove(image);
        }
    }

    /// <summary>
    /// Shows <paramref name="text"/> as the owner's message at the transcript's end, after the newest turn the Host has recorded; false
    /// when one already shows, which stays.
    /// </summary>
    internal bool Show(string text)
    {
        if (Block is not null)
        {
            return false;
        }

        var block = new PromptBlock(TurnId);
        block.Show(text, cut: false);
        block.Enter();
        long after = _transcript.Turns.LastOrDefault(static turn => turn.Record is not null)?.Seq ?? 0;
        (Block, Text, _after) = (block, text, after);
        _transcript.Blocks.Insert(_transcript.Blocks.Count - (_transcript.HasNotice ? 1 : 0), block);
        return true;
    }

    /// <summary>Takes the bubble away, the Host not having taken its message; false when none of <paramref name="text"/> shows.</summary>
    internal bool Withdraw(string? text = null)
    {
        if (Block is not { } block || (text is not null && !string.Equals(text, Text, StringComparison.Ordinal)))
        {
            return false;
        }

        Rendered();
        _transcript.Blocks.Remove(block);
        (Block, Text) = (null, null);
        return true;
    }

    /// <summary>
    /// Gives the bubble to <paramref name="turn"/>, new to the transcript at sequence <paramref name="seq"/>, when it came after the message
    /// was sent: the turn's own prompt block, with the same words, to be put in its place unfaded. Null when it does not take it.
    /// </summary>
    internal PromptBlock? Hand(TurnViewModel turn, long seq)
    {
        if (Text is not { } text || seq <= _after)
        {
            return null;
        }

        PromptBlock own = turn.Block("prompt", () => new PromptBlock(turn.TurnId));
        own.Show(text, cut: false);
        turn.Adopted = own;
        _taken = true;
        Withdraw();
        return own;
    }
}
