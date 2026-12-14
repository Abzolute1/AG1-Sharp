using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One block of the transcript (v11 stage B, audit D2 and D14): the user's message, the model's text, its thinking, a group of
/// its tool calls, the files a turn changed, a plan, how a turn ended, what is running now, or a notice. A block is made once
/// for its place in its turn and then changed in place, by what streams and by what the Host reads again, so the view that
/// shows it is never rebuilt, and what the reader opened stays open. The transcript lists every turn's blocks in one flat
/// list, which the view virtualises.
/// </summary>
public abstract class TranscriptBlock : ObservableObject
{
    private bool _entering;

    /// <summary>A block of turn <paramref name="turnId"/>, at <paramref name="key"/> in it.</summary>
    protected TranscriptBlock(string turnId, string key)
    {
        TurnId = turnId;
        Key = key;
    }

    /// <summary>The turn it belongs to; empty for a block of the transcript's own, such as a notice.</summary>
    public string TurnId { get; }

    /// <summary>Its place in its turn, the same for the stream's version of it and the Host's.</summary>
    public string Key { get; }

    /// <summary>Whether it is the first block of its turn, so that the view sets turns apart.</summary>
    public virtual bool StartsTurn => false;

    /// <summary>Whether it arrived while the reader watched, once: the view fades it in the first time it shows it, and never again.</summary>
    public bool TakeEntrance()
    {
        bool entering = _entering;
        _entering = false;
        return entering;
    }

    /// <summary>Marks the block as one that arrived while the reader watched.</summary>
    internal void Enter() => _entering = true;
}
