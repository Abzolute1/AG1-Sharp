namespace Ag1.ToolHost.Strength;

/// <summary>
/// Cuts JavaScript source into tokens (2026-12-10, the strength check), so that a change is only ever made to an operator, a name or a number
/// of the code itself, never inside a string, a template literal's text, a comment or a regular expression. Comments and white space are
/// skipped. It follows the language's lexical grammar where that is decidable from the tokens alone:
/// <list type="bullet">
/// <item>a template literal's <c>${</c> opens a substitution whose own braces are counted, so its closing <c>}</c> resumes the template's
/// text, templates nested inside substitutions included;</item>
/// <item>a <c>/</c> starts a regular expression where an expression may start and divides where one has just ended: after a name, a
/// literal, <c>]</c> or <c>)</c> it divides, except after a keyword such as <c>return</c> or <c>typeof</c>, and after the <c>)</c> that closes
/// the condition of <c>if</c>, <c>while</c>, <c>for</c> or <c>with</c>; after <c>}</c> it starts a regular expression, the common case of a
/// block before a statement. A <c>/</c> inside a regular expression's character class does not end it.</item>
/// </list>
/// What is not JavaScript (JSX, TypeScript's types) is cut as best it can be; a change made there at worst fails to run, which the tests
/// count as caught. An unterminated literal ends at the end of its line, or of the text.
/// </summary>
internal static class JsTokenizer
{
    private static readonly string[] Punctuators =
    [
        ">>>=", "...", "===", "!==", "**=", "<<=", ">>=", ">>>", "&&=", "||=", "??=",
        "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "**",
    ];

    /// <summary>The keywords after which an expression starts, so that a <c>/</c> there starts a regular expression.</summary>
    private static readonly HashSet<string> ExpressionKeywords = new(StringComparer.Ordinal)
    {
        "return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await", "extends",
    };

    /// <summary>The keywords whose parenthesised condition may be followed by a statement that starts with a regular expression.</summary>
    private static readonly HashSet<string> ConditionKeywords = new(StringComparer.Ordinal) { "if", "while", "for", "with" };

    /// <summary>The tokens of <paramref name="source"/>, in order.</summary>
    public static IReadOnlyList<JsToken> Tokenize(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Cutter(source).Run();
    }

    private sealed class Cutter
    {
        private readonly string _s;
        private readonly List<JsToken> _tokens = [];

        /// <summary>For each open brace, whether it is a template substitution's.</summary>
        private readonly Stack<bool> _braces = new();

        /// <summary>For each open parenthesis, whether it holds the condition of <c>if</c>, <c>while</c>, <c>for</c> or <c>with</c>.</summary>
        private readonly Stack<bool> _parens = new();

        private int _at;
        private int _line = 1;

        /// <summary>Whether the last <c>)</c> closed a condition.</summary>
        private bool _closedCondition;

        public Cutter(string source) => _s = source;

        public List<JsToken> Run()
        {
            if (_s.StartsWith("#!", StringComparison.Ordinal))
            {
                SkipLine();
            }

            while (true)
            {
                SkipSpaceAndComments();
                if (_at >= _s.Length)
                {
                    return _tokens;
                }

                char c = _s[_at];
                if (c is '"' or '\'')
                {
                    String(c);
                }
                else if (c == '`')
                {
                    Template(_at, _line, _at + 1);
                }
                else if (char.IsAsciiDigit(c) || (c == '.' && _at + 1 < _s.Length && char.IsAsciiDigit(_s[_at + 1])))
                {
                    Number();
                }
                else if (IsNameStart(c) || (c == '#' && _at + 1 < _s.Length && IsNameStart(_s[_at + 1])))
                {
                    Name();
                }
                else if (c == '/' && RegexAllowed() && Regex())
                {
                    // Cut as a regular expression.
                }
                else if (c == '}' && _braces.Count > 0 && _braces.Peek())
                {
                    _braces.Pop();
                    Template(_at, _line, _at + 1);
                }
                else
                {
                    Punctuator();
                }
            }
        }

        private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c is '$' or '_' or '\\' || (c > 127 && char.IsLetter(c));

        private static bool IsNamePart(char c) => char.IsAsciiLetterOrDigit(c) || c is '$' or '_' or '\\' or '‌' or '‍' || (c > 127 && char.IsLetterOrDigit(c));

        private void Add(JsTokenKind kind, int start, int line) => _tokens.Add(new JsToken(kind, start, _at - start, line));

        /// <summary>Whether a <c>/</c> here starts a regular expression: whether an expression may start after the last token.</summary>
        private bool RegexAllowed()
        {
            if (_tokens.Count == 0)
            {
                return true;
            }

            JsToken last = _tokens[^1];
            return last.Kind switch
            {
                JsTokenKind.Number or JsTokenKind.String or JsTokenKind.Regex => false,
                JsTokenKind.Template => _s[last.End - 1] == '{',
                JsTokenKind.Identifier => ExpressionKeywords.Contains(last.Text(_s)) && (_tokens.Count < 2 || !_tokens[^2].Is(_s, ".")),
                _ => last.Text(_s) switch
                {
                    ")" => _closedCondition,
                    "]" or "++" or "--" => false,
                    _ => true,
                },
            };
        }

        private void SkipSpaceAndComments()
        {
            while (_at < _s.Length)
            {
                char c = _s[_at];
                if (c == '\n')
                {
                    _line++;
                    _at++;
                }
                else if (char.IsWhiteSpace(c) || c == '﻿')
                {
                    _at++;
                }
                else if (c == '/' && _at + 1 < _s.Length && _s[_at + 1] == '/')
                {
                    SkipLine();
                }
                else if (c == '/' && _at + 1 < _s.Length && _s[_at + 1] == '*')
                {
                    int end = _s.IndexOf("*/", _at + 2, StringComparison.Ordinal);
                    int stop = end < 0 ? _s.Length : end + 2;
                    CountLines(_at, stop);
                    _at = stop;
                }
                else
                {
                    return;
                }
            }
        }

        private void SkipLine()
        {
            int end = _s.IndexOf('\n', _at);
            _at = end < 0 ? _s.Length : end;
        }

        private void CountLines(int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (_s[i] == '\n')
                {
                    _line++;
                }
            }
        }

        private void String(char quote)
        {
            int start = _at, line = _line;
            _at++;
            while (_at < _s.Length && _s[_at] != quote && _s[_at] != '\n')
            {
                if (_s[_at] == '\\' && _at + 1 < _s.Length)
                {
                    // An escape, a line continuation among them, of either line end.
                    _at = Escaped(_at);
                    continue;
                }

                _at++;
            }

            _at = Math.Min(_at + (_at < _s.Length && _s[_at] == quote ? 1 : 0), _s.Length);
            Add(JsTokenKind.String, start, line);
        }

        /// <summary>A template's text from <paramref name="start"/>, its content from <paramref name="from"/>, to <c>${</c> or its closing backtick.</summary>
        private void Template(int start, int line, int from)
        {
            _at = from;
            while (_at < _s.Length)
            {
                char c = _s[_at];
                if (c == '\\' && _at + 1 < _s.Length)
                {
                    _at = Escaped(_at);
                    continue;
                }

                if (c == '`')
                {
                    _at++;
                    Add(JsTokenKind.Template, start, line);
                    return;
                }

                if (c == '$' && _at + 1 < _s.Length && _s[_at + 1] == '{')
                {
                    _at += 2;
                    _braces.Push(true);
                    Add(JsTokenKind.Template, start, line);
                    return;
                }

                _line += c == '\n' ? 1 : 0;
                _at++;
            }

            Add(JsTokenKind.Template, start, line);
        }

        /// <summary>The index after the escape at <paramref name="backslash"/>; a line continuation counts its line, <c>\r\n</c> as one.</summary>
        private int Escaped(int backslash)
        {
            int next = backslash + 1;
            if (_s[next] == '\r' && next + 1 < _s.Length && _s[next + 1] == '\n')
            {
                next++;
            }

            _line += _s[next] == '\n' ? 1 : 0;
            return next + 1;
        }

        private void Number()
        {
            int start = _at;
            if (_s[_at] == '0' && _at + 1 < _s.Length && _s[_at + 1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
            {
                _at += 2;
            }

            while (_at < _s.Length)
            {
                char c = _s[_at];
                bool exponentSign = c is '+' or '-' && _at > start && _s[_at - 1] is 'e' or 'E' && !IsRadix(start);
                if (IsNamePart(c) || c == '.' || exponentSign)
                {
                    _at++;
                }
                else
                {
                    break;
                }
            }

            Add(JsTokenKind.Number, start, _line);
        }

        private bool IsRadix(int start) => _s[start] == '0' && start + 1 < _s.Length && _s[start + 1] is 'x' or 'X';

        private void Name()
        {
            int start = _at;
            _at++;
            while (_at < _s.Length && IsNamePart(_s[_at]))
            {
                _at++;
            }

            Add(JsTokenKind.Identifier, start, _line);
        }

        /// <summary>A regular expression from the <c>/</c> here; false, nothing consumed, when the line ends before it does.</summary>
        private bool Regex()
        {
            int start = _at;
            int at = _at + 1;
            bool inClass = false;
            while (at < _s.Length)
            {
                char c = _s[at];
                if (c is '\n' or '\r')
                {
                    return false;
                }

                if (c == '\\')
                {
                    at += 2;
                    continue;
                }

                if (c == '[')
                {
                    inClass = true;
                }
                else if (c == ']')
                {
                    inClass = false;
                }
                else if (c == '/' && !inClass)
                {
                    break;
                }

                at++;
            }

            if (at >= _s.Length)
            {
                return false;
            }

            at++;
            while (at < _s.Length && IsNamePart(_s[at]))
            {
                at++;
            }

            _at = at;
            Add(JsTokenKind.Regex, start, _line);
            return true;
        }

        private void Punctuator()
        {
            int start = _at;
            string? found = null;
            foreach (string candidate in Punctuators)
            {
                if (string.CompareOrdinal(_s, _at, candidate, 0, candidate.Length) == 0
                    && !(string.Equals(candidate, "?.", StringComparison.Ordinal) && _at + 2 < _s.Length && char.IsAsciiDigit(_s[_at + 2])))
                {
                    found = candidate;
                    break;
                }
            }

            _at += found?.Length ?? 1;
            char single = _s[start];
            if (found is null && single == '(')
            {
                _parens.Push(_tokens.Count > 0 && _tokens[^1].Kind == JsTokenKind.Identifier && ConditionKeywords.Contains(_tokens[^1].Text(_s)));
            }
            else if (found is null && single == ')')
            {
                _closedCondition = _parens.Count > 0 && _parens.Pop();
            }
            else if (found is null && single == '{')
            {
                _braces.Push(false);
            }
            else if (found is null && single == '}' && _braces.Count > 0)
            {
                _braces.Pop();
            }

            Add(JsTokenKind.Punctuator, start, _line);
        }
    }
}
