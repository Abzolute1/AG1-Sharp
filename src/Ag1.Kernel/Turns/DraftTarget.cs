using System.Text;

namespace Ag1.Kernel.Turns;

/// <summary>
/// Reads one string member of a tool call's arguments while the model is still writing them (D-P8-65): the arguments arrive as
/// fragments of JSON text, and the member's value is known as soon as its closing quote is read (for a command, as soon as its first
/// line is). A small state machine over the characters, fed fragment by fragment: it keeps only the member's value, at most
/// <see cref="MaxValue"/> characters, and skips everything else without keeping it, so its memory is bounded and its time is linear
/// in what it is fed, whatever it is fed. Anything that is not the start of a JSON object, or that stops being one, ends the reading
/// with no target: it never guesses. Only members of the outer object count.
/// </summary>
internal sealed class DraftTarget
{
    /// <summary>The most characters of the value it keeps; a longer value is cut.</summary>
    public const int MaxValue = 512;

    /// <summary>The longest member name it compares; a longer one is never the member.</summary>
    private const int MaxKey = 32;

    /// <summary>The deepest nesting it follows inside a value before it stops.</summary>
    private const int MaxDepth = 10_000;

    private readonly string _member;
    private readonly bool _firstLine;
    private readonly StringBuilder _key = new();
    private readonly StringBuilder _value = new();
    private State _state = State.Start;
    private State _afterEscape;
    private int _hex;
    private int _code;
    private int _depth;
    private bool _nestedString;
    private bool _nestedEscape;
    private bool _capturing;

    /// <summary>A reader of the member <paramref name="member"/>; with <paramref name="firstLine"/>, its first line is enough.</summary>
    public DraftTarget(string member, bool firstLine = false)
    {
        _member = member;
        _firstLine = firstLine;
    }

    private enum State
    {
        Start,
        ExpectKey,
        Key,
        AfterKey,
        BeforeValue,
        Value,
        Escape,
        Unicode,
        Nested,
        Scalar,
        AfterValue,
        Found,
        Ended,
        Broken,
    }

    /// <summary>The member's value, cleaned for showing; null while it is not known, and for good when the text is not JSON.</summary>
    public string? Target { get; private set; }

    /// <summary>Whether reading has stopped: the target was found, the object ended, or the text is not what it should be.</summary>
    public bool IsDone => _state is State.Found or State.Ended or State.Broken;

    /// <summary>Reads the next fragment of the arguments.</summary>
    public void Feed(ReadOnlySpan<char> fragment)
    {
        foreach (char one in fragment)
        {
            if (IsDone)
            {
                return;
            }

            Step(one);
        }
    }

    /// <summary>
    /// The value as shown: control and direction characters are spaces, runs of spaces one, no space at the ends, at most
    /// <see cref="MaxValue"/> characters; null when nothing is left.
    /// </summary>
    internal static string? Clean(string value)
    {
        var shown = new StringBuilder(Math.Min(value.Length, MaxValue));
        bool space = false;
        for (int index = 0; index < value.Length; index++)
        {
            char one = value[index];
            bool pair = char.IsHighSurrogate(one) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]);
            bool blank = !pair && (char.IsWhiteSpace(one) || char.IsControl(one) || char.IsSurrogate(one) || IsDirection(one));
            if (blank)
            {
                space = shown.Length > 0;
                continue;
            }

            if (shown.Length + (space ? 1 : 0) + (pair ? 2 : 1) > MaxValue)
            {
                break;
            }

            if (space)
            {
                shown.Append(' ');
                space = false;
            }

            shown.Append(one);
            if (pair)
            {
                shown.Append(value[++index]);
            }
        }

        return shown.Length == 0 ? null : shown.ToString();
    }

    private static bool IsDirection(char one) => one is '؜' or '‎' or '‏' or (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩') or '﻿';

    private static bool IsSpace(char one) => one is ' ' or '\t' or '\r' or '\n';

    private void Step(char one)
    {
        switch (_state)
        {
            case State.Start:
                _state = IsSpace(one) ? State.Start : one == '{' ? State.ExpectKey : State.Broken;
                break;
            case State.ExpectKey:
                if (one == '"')
                {
                    _key.Clear();
                    _state = State.Key;
                }
                else if (one == '}')
                {
                    _state = State.Ended;
                }
                else if (!IsSpace(one))
                {
                    _state = State.Broken;
                }

                break;
            case State.Key:
            case State.Value:
                InString(one);
                break;
            case State.Escape:
                Escaped(one);
                break;
            case State.Unicode:
                Unicode(one);
                break;
            case State.AfterKey:
                _state = IsSpace(one) ? State.AfterKey : one == ':' ? State.BeforeValue : State.Broken;
                break;
            case State.BeforeValue:
                BeforeValue(one);
                break;
            case State.Nested:
                Nested(one);
                break;
            case State.Scalar:
                _state = one == ',' ? State.ExpectKey : one == '}' ? State.Ended : one is '{' or '[' or '"' or ':' ? State.Broken : State.Scalar;
                break;
            case State.AfterValue:
                _state = IsSpace(one) ? State.AfterValue : one == ',' ? State.ExpectKey : one == '}' ? State.Ended : State.Broken;
                break;
        }
    }

    private void BeforeValue(char one)
    {
        if (IsSpace(one))
        {
            return;
        }

        switch (one)
        {
            case '"':
                _capturing = _key.Length <= MaxKey && string.Equals(_key.ToString(), _member, StringComparison.Ordinal);
                _value.Clear();
                _state = State.Value;
                break;
            case '{' or '[':
                (_depth, _nestedString, _nestedEscape) = (1, false, false);
                _state = State.Nested;
                break;
            case ',' or '}' or ']' or ':':
                _state = State.Broken;
                break;
            default:
                _state = State.Scalar;
                break;
        }
    }

    private void InString(char one)
    {
        if (one == '\\')
        {
            _afterEscape = _state;
            _state = State.Escape;
            return;
        }

        if (one == '"')
        {
            if (_state == State.Key)
            {
                _state = State.AfterKey;
                return;
            }

            if (_capturing)
            {
                Found();
                return;
            }

            _state = State.AfterValue;
            return;
        }

        if (one < ' ')
        {
            // A raw control character inside a string is not JSON.
            _state = State.Broken;
            return;
        }

        Add(one);
    }

    private void Escaped(char one)
    {
        char? plain = one switch
        {
            '"' => '"',
            '\\' => '\\',
            '/' => '/',
            'b' => '\b',
            'f' => '\f',
            'n' => '\n',
            'r' => '\r',
            't' => '\t',
            _ => null,
        };
        if (one == 'u')
        {
            (_hex, _code) = (0, 0);
            _state = State.Unicode;
            return;
        }

        if (plain is not { } decoded)
        {
            _state = State.Broken;
            return;
        }

        _state = _afterEscape;
        Add(decoded);
    }

    private void Unicode(char one)
    {
        int digit = one switch
        {
            >= '0' and <= '9' => one - '0',
            >= 'a' and <= 'f' => one - 'a' + 10,
            >= 'A' and <= 'F' => one - 'A' + 10,
            _ => -1,
        };
        if (digit < 0)
        {
            _state = State.Broken;
            return;
        }

        _code = (_code * 16) + digit;
        if (++_hex == 4)
        {
            _state = _afterEscape;
            Add((char)_code);
        }
    }

    private void Add(char one)
    {
        if (_state == State.Key)
        {
            if (_key.Length <= MaxKey)
            {
                _key.Append(one);
            }

            return;
        }

        if (!_capturing)
        {
            return;
        }

        if (_firstLine && one is '\n' or '\r' && Clean(_value.ToString()) is not null)
        {
            // A command's first line is enough to say what it runs.
            Found();
            return;
        }

        if (_value.Length < MaxValue)
        {
            _value.Append(one);
        }
    }

    private void Found()
    {
        Target = Clean(_value.ToString());
        if (Target is null)
        {
            // An empty value says nothing; a later member of the same name may.
            _capturing = false;
            _state = State.AfterValue;
            return;
        }

        _state = State.Found;
    }

    private void Nested(char one)
    {
        if (_nestedString)
        {
            if (_nestedEscape)
            {
                _nestedEscape = false;
            }
            else if (one == '\\')
            {
                _nestedEscape = true;
            }
            else if (one == '"')
            {
                _nestedString = false;
            }

            return;
        }

        switch (one)
        {
            case '"':
                _nestedString = true;
                break;
            case '{' or '[':
                // Deeper than any arguments go is not what a model writes.
                _state = ++_depth > MaxDepth ? State.Broken : State.Nested;
                break;
            case '}' or ']':
                if (--_depth == 0)
                {
                    _state = State.AfterValue;
                }

                break;
        }
    }
}
