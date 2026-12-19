using System.Globalization;
using System.Numerics;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// The places in a JavaScript source where a strength check may make a change (2026-12-10), each with the one change it makes there, from
/// operators chosen because a change of them rarely leaves what the code does unchanged:
/// <list type="bullet">
/// <item>a comparison flipped: <c>===</c> and <c>!==</c>, <c>==</c> and <c>!=</c>, <c>&lt;</c> and <c>&gt;=</c>, <c>&gt;</c> and <c>&lt;=</c>;</item>
/// <item><c>&amp;&amp;</c> and <c>||</c> swapped;</item>
/// <item>a binary <c>+</c> and <c>-</c> swapped, only after an operand (a name, a literal, <c>)</c> or <c>]</c>) and never beside another
/// <c>+</c> or <c>-</c>, where the swap would make <c>++</c> or <c>--</c>;</item>
/// <item><c>true</c> and <c>false</c> swapped, not as a property name after <c>.</c>;</item>
/// <item>a decimal number made one greater, <c>0</c> to <c>1</c>, <c>1.5</c> to <c>2.5</c>, <c>7n</c> to <c>8n</c>; not a hexadecimal, octal,
/// binary or exponent form, one with separators, or a legacy octal;</item>
/// <item>the condition of <c>if (c)</c> negated: <c>if (!(c))</c>.</item>
/// </list>
/// Only tokens of the code itself are changed (<see cref="JsTokenizer"/>), never text inside a string, a template, a comment or a regular
/// expression.
/// </summary>
internal static class MutationSites
{
    private static readonly Dictionary<string, string> Flips = new(StringComparer.Ordinal)
    {
        ["==="] = "!==",
        ["!=="] = "===",
        ["=="] = "!=",
        ["!="] = "==",
        ["<"] = ">=",
        [">="] = "<",
        [">"] = "<=",
        ["<="] = ">",
        ["&&"] = "||",
        ["||"] = "&&",
    };

    /// <summary>The names after which a <c>+</c> or <c>-</c> is unary: they end no operand.</summary>
    private static readonly HashSet<string> OperatorWords = new(StringComparer.Ordinal)
    {
        "return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await", "extends",
    };

    /// <summary>Every change <paramref name="source"/> allows, in order of position.</summary>
    public static IReadOnlyList<Mutation> Find(string path, string source)
    {
        IReadOnlyList<JsToken> tokens = JsTokenizer.Tokenize(source);
        var found = new List<Mutation>();
        for (int i = 0; i < tokens.Count; i++)
        {
            JsToken token = tokens[i];
            JsToken? before = i > 0 ? tokens[i - 1] : null;
            string text = token.Text(source);
            string? replacement = token.Kind switch
            {
                JsTokenKind.Punctuator when Flips.TryGetValue(text, out string? flipped) => flipped,
                JsTokenKind.Punctuator when text is "+" or "-" && Binary(source, before) && !Beside(source, token) => string.Equals(text, "+", StringComparison.Ordinal) ? "-" : "+",
                JsTokenKind.Identifier when text is "true" or "false" && !Member(source, before) => string.Equals(text, "true", StringComparison.Ordinal) ? "false" : "true",
                JsTokenKind.Number => Greater(text),
                _ => null,
            };
            if (replacement is not null)
            {
                found.Add(new Mutation(path, token.Line, [new TextEdit(token.Start, token.Length, replacement)]));
            }
            else if (token.Kind == JsTokenKind.Identifier && string.Equals(text, "if", StringComparison.Ordinal) && !Member(source, before) && Condition(source, tokens, i) is { } condition)
            {
                found.Add(new Mutation(path, token.Line, [new TextEdit(condition.Open + 1, 0, "!("), new TextEdit(condition.Close, 0, ")")]));
            }
        }

        return found;
    }

    /// <summary>Whether a <c>+</c> or <c>-</c> after <paramref name="before"/> is binary: it follows an operand.</summary>
    private static bool Binary(string source, JsToken? before) => before is { } last && last.Kind switch
    {
        JsTokenKind.Number or JsTokenKind.String or JsTokenKind.Regex => true,
        JsTokenKind.Template => source[last.End - 1] == '`',
        JsTokenKind.Identifier => !OperatorWords.Contains(last.Text(source)),
        _ => last.Is(source, ")") || last.Is(source, "]"),
    };

    /// <summary>Whether a <c>+</c> or <c>-</c> touches another, so that swapping it would make <c>++</c> or <c>--</c>.</summary>
    private static bool Beside(string source, JsToken token) =>
        (token.Start > 0 && source[token.Start - 1] is '+' or '-') || (token.End < source.Length && source[token.End] is '+' or '-');

    /// <summary>Whether the name after <paramref name="before"/> is a property, after <c>.</c> or <c>?.</c>.</summary>
    private static bool Member(string source, JsToken? before) => before is { } last && (last.Is(source, ".") || last.Is(source, "?."));

    /// <summary>A decimal number one greater; null for any other form of number.</summary>
    private static string? Greater(string number)
    {
        bool big = number.EndsWith('n');
        string digits = big ? number[..^1] : number;
        if (digits.Length == 0 || digits.Any(static c => !char.IsAsciiDigit(c) && c != '.') || digits.Count(static c => c == '.') > 1
            || (digits.Length > 1 && digits[0] == '0' && digits[1] != '.') || (big && digits.Contains('.', StringComparison.Ordinal)))
        {
            return null;
        }

        int point = digits.IndexOf('.', StringComparison.Ordinal);
        string whole = point < 0 ? digits : digits[..point];
        string rest = point < 0 ? string.Empty : digits[point..];
        BigInteger value = whole.Length == 0 ? BigInteger.Zero : BigInteger.Parse(whole, NumberStyles.None, CultureInfo.InvariantCulture);
        return (value + 1).ToString(CultureInfo.InvariantCulture) + rest + (big ? "n" : string.Empty);
    }

    /// <summary>The parentheses of the condition after the <c>if</c> at <paramref name="index"/>; null when it is not followed by one.</summary>
    private static (int Open, int Close)? Condition(string source, IReadOnlyList<JsToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || !tokens[index + 1].Is(source, "("))
        {
            return null;
        }

        int depth = 0;
        for (int i = index + 1; i < tokens.Count; i++)
        {
            depth += tokens[i].Is(source, "(") ? 1 : tokens[i].Is(source, ")") ? -1 : 0;
            if (depth == 0)
            {
                return i == index + 2 ? null : (tokens[index + 1].Start, tokens[i].Start);
            }
        }

        return null;
    }
}
