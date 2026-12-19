using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What a turn's events say for its running line (D-P8-65): which of the model's streams spoke last, the tool call it writes, the tokens
/// the server counts, and when anything was last heard, so that a silence can be told from work.
/// </summary>
internal static class TurnSignals
{
    /// <summary>
    /// How many tokens the server may count beyond what the streams showed before the line says it generates something unseen: a few
    /// lines' worth, more than a chunk of text or a server's own count running ahead of the stream.
    /// </summary>
    public const int UnseenTokens = 64;

    /// <summary>Notes that <paramref name="turn"/> heard from the model at <paramref name="now"/>, its stream last saying <paramref name="signal"/>.</summary>
    public static void Heard(TurnViewModel turn, LiveSource signal, DateTimeOffset now)
    {
        turn.Heard = now;
        turn.Signal = signal;
        if (signal is LiveSource.Waiting)
        {
            turn.Tokens = (0, 0);
        }
        else if (signal is not LiveSource.Working)
        {
            turn.Tokens = turn.Tokens with { Seen = turn.Tokens.Generated };
        }
    }

    /// <summary>The model writes call <paramref name="call"/> of its answer, of <paramref name="tool"/>: a call of the same tool right after the last is counted on.</summary>
    public static void Draft(TurnViewModel turn, string tool, int call, long chars, string? target, DateTimeOffset now)
    {
        (string Tool, int Call, long Chars, string? Target, int Run) last = turn.Draft;
        bool sameTool = string.Equals(last.Tool, tool, StringComparison.Ordinal);
        bool same = turn.Signal == LiveSource.Drafting && last.Call == call && sameTool;
        bool next = !same && sameTool && last.Call > 0 && call == last.Call + 1;
        turn.Draft = (tool, call, chars, target ?? (same ? last.Target : null), same ? last.Run : next ? last.Run + 1 : 1);
        Heard(turn, LiveSource.Drafting, now);
    }

    /// <summary>The server counts <paramref name="generated"/> tokens for the request; false when that is no more than it said before.</summary>
    public static bool Rate(TurnViewModel turn, int generated, DateTimeOffset now)
    {
        if (generated <= turn.Tokens.Generated)
        {
            return false;
        }

        turn.Tokens = (generated, turn.Signal is LiveSource.Waiting ? generated : turn.Tokens.Seen);
        turn.Heard = now;
        if (turn.Signal is LiveSource.Waiting or LiveSource.Thinking or LiveSource.Answer or LiveSource.Drafting && generated - turn.Tokens.Seen >= UnseenTokens)
        {
            turn.Signal = LiveSource.Generating;
        }

        return true;
    }

    /// <summary>Applies activity from the Host and ignores unknown or incomplete updates.</summary>
    public static bool Activity(TurnViewModel turn, string state, string tool, int call, long chars, string? target, int processed, int total, DateTimeOffset now)
    {
        switch (state)
        {
            case TurnActivityStates.Drafting:
                turn.Retrying = false;
                Draft(turn, tool, call, chars, target, now);
                break;
            case TurnActivityStates.Waiting:
                Heard(turn, LiveSource.Waiting, now);
                break;
            case TurnActivityStates.Reading when total > 0:
                turn.Reading = (Math.Clamp(processed, 0, total), total);
                Heard(turn, LiveSource.Reading, now);
                break;
            case TurnActivityStates.CreatingImage:
                Heard(turn, LiveSource.CreatingImage, now);
                break;
            case TurnActivityStates.EditingImage:
                Heard(turn, LiveSource.EditingImage, now);
                break;
            case TurnActivityStates.ServerAway:
                Heard(turn, LiveSource.ServerAway, now);
                break;
            default:
                return false;
        }

        return true;
    }
}
