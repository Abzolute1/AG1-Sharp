using System.Text;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Gathers what a turn streams and shows it once per pass of the UI thread, not once per token (plan revision 87,
/// design notes C32): consecutive pieces of a turn's text, or of its thinking, become one change. Every
/// other change of the stream goes through the same queue, so their order is kept; a resync's clearing can therefore never
/// overtake text that arrived after it.
/// </summary>
internal sealed class StreamBatch
{
    private readonly Lock _gate = new();
    private readonly IUiDispatcher _ui;
    private readonly Action<string, string> _text;
    private readonly Action<string, string> _thinking;
    private List<object> _pending = [];
    private bool _scheduled;

    /// <summary>A batch that shows its changes through <paramref name="ui"/>.</summary>
    /// <param name="ui">The UI thread.</param>
    /// <param name="text">Shows text of a turn, given the turn's id and the text.</param>
    /// <param name="thinking">Shows thinking of a turn, given the turn's id and the text.</param>
    public StreamBatch(IUiDispatcher ui, Action<string, string> text, Action<string, string> thinking)
    {
        _ui = ui;
        _text = text;
        _thinking = thinking;
    }

    /// <summary>Text of <paramref name="turn"/>; called on any thread.</summary>
    public void Text(string turn, string text) => Add(turn, thinking: false, text);

    /// <summary>Thinking of <paramref name="turn"/>; called on any thread.</summary>
    public void Thinking(string turn, string text) => Add(turn, thinking: true, text);

    /// <summary>Any other change, made in its place among the pieces of text; called on any thread.</summary>
    public void Then(Action change)
    {
        bool post;
        lock (_gate)
        {
            _pending.Add(change);
            post = Schedule();
        }

        PostIf(post);
    }

    private void Add(string turn, bool thinking, string text)
    {
        bool post;
        lock (_gate)
        {
            if (_pending.Count > 0 && _pending[^1] is Piece last && last.Thinking == thinking && string.Equals(last.Turn, turn, StringComparison.Ordinal))
            {
                last.Text.Append(text);
            }
            else
            {
                _pending.Add(new Piece(turn, thinking, new StringBuilder(text)));
            }

            post = Schedule();
        }

        PostIf(post);
    }

    /// <summary>Under the lock: whether a pass must be asked for, the first change since the last one.</summary>
    private bool Schedule()
    {
        if (_scheduled)
        {
            return false;
        }

        _scheduled = true;
        return true;
    }

    /// <summary>Outside the lock, so that a dispatcher that runs the pass at once never runs it under the lock.</summary>
    private void PostIf(bool post)
    {
        if (post)
        {
            _ui.Post(Flush);
        }
    }

    /// <summary>On the UI thread: everything gathered since the last pass, in order.</summary>
    private void Flush()
    {
        List<object> taken;
        lock (_gate)
        {
            taken = _pending;
            _pending = [];
            _scheduled = false;
        }

        foreach (object change in taken)
        {
            switch (change)
            {
                case Piece { Thinking: true } piece:
                    _thinking(piece.Turn, piece.Text.ToString());
                    break;
                case Piece piece:
                    _text(piece.Turn, piece.Text.ToString());
                    break;
                case Action other:
                    other();
                    break;
            }
        }
    }

    private sealed record Piece(string Turn, bool Thinking, StringBuilder Text);
}
