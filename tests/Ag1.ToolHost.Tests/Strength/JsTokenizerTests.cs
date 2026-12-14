using Ag1.ToolHost.Strength;

namespace Ag1.ToolHost.Tests.Strength;

/// <summary>
/// The strength check's tokenizer (2026-12-10) on the cases a naive one gets wrong: division or regular expression, templates with nested
/// substitutions, comments and strings that hold operators, line continuations.
/// </summary>
public sealed class JsTokenizerTests
{
    [Theory]
    [InlineData("a / b / c", 0)]
    [InlineData("x = /ab\\/c[/]d/g.test(s)", 1)]
    [InlineData("if (x) /re/.test(y)", 1)]
    [InlineData("while (i < n) /x+/g.exec(s)", 1)]
    [InlineData("(a) / 2 / (b)", 0)]
    [InlineData("f(a) / g(b)", 0)]
    [InlineData("return /x/.source", 1)]
    [InlineData("o.return / 2", 0)]
    [InlineData("x++ / 2", 0)]
    [InlineData("a[0] / a[1]", 0)]
    [InlineData("function f() {}\n/re/.test(s)", 1)]
    [InlineData("({}) / 2", 0)]
    [InlineData("typeof /x/", 1)]
    [InlineData("x = a\n/ b / c", 0)]
    [InlineData("s = `${a}` / 2", 0)]
    [InlineData("s = `${ /}/.source }`", 1)]
    [InlineData("1 / 2 /* / */ / 3", 0)]
    public void A_slash_is_a_regular_expression_only_where_an_expression_starts(string source, int regexes)
    {
        IReadOnlyList<JsToken> tokens = JsTokenizer.Tokenize(source);

        Assert.Equal(regexes, tokens.Count(static token => token.Kind == JsTokenKind.Regex));
    }

    [Fact]
    public void A_regular_expression_ends_after_its_flags_and_a_slash_in_its_class_does_not_end_it()
    {
        const string Source = "x = /ab\\/c[/]d/gi.test(s)";

        JsToken regex = JsTokenizer.Tokenize(Source).Single(static token => token.Kind == JsTokenKind.Regex);

        Assert.Equal("/ab\\/c[/]d/gi", regex.Text(Source));
    }

    [Fact]
    public void A_template_cuts_its_substitutions_into_tokens_and_keeps_its_text_whole_however_deeply_nested()
    {
        const string Source = "s = `a > ${ b + `c === ${ d > e ? { k: 1 }.k : 2 } f && g` } h || i` + j";

        IReadOnlyList<JsToken> tokens = JsTokenizer.Tokenize(Source);
        string[] punctuators = [.. tokens.Where(static token => token.Kind == JsTokenKind.Punctuator).Select(token => token.Text(Source))];

        Assert.Equal(["=", "+", ">", "?", "{", ":", "}", ".", ":", "+"], punctuators);
        Assert.Equal<string>(["s", "b", "d", "e", "k", "k", "j"], [.. tokens.Where(static token => token.Kind == JsTokenKind.Identifier).Select(token => token.Text(Source))]);
        Assert.DoesNotContain(tokens, token => token.Kind == JsTokenKind.Punctuator && token.Text(Source) is "===" or "&&" or "||");
        Assert.Equal(4, tokens.Count(static token => token.Kind == JsTokenKind.Template));
    }

    [Fact]
    public void Comments_strings_and_continued_lines_hide_the_operators_they_hold()
    {
        const string Source = "// a > b && c\n/* c === d\n || e */ x = 'it\\'s && y' + \"a === b\\\r\nc < d\" - z;";

        IReadOnlyList<JsToken> tokens = JsTokenizer.Tokenize(Source);

        Assert.Equal<string>(["=", "+", "-", ";"], [.. tokens.Where(static token => token.Kind == JsTokenKind.Punctuator).Take(4).Select(token => token.Text(Source))]);
        Assert.Equal(2, tokens.Count(static token => token.Kind == JsTokenKind.String));
        JsToken z = tokens.Single(token => token.Kind == JsTokenKind.Identifier && string.Equals(token.Text(Source), "z", StringComparison.Ordinal));
        Assert.Equal(4, z.Line);
    }

    [Fact]
    public void A_hashbang_and_numbers_of_every_form_are_one_token_each()
    {
        const string Source = "#!/usr/bin/env node\nx = 0x1F + 1_000 + 1.5e-3 + .5 + 10n + 0b11 + a?.b + c?.5:1";

        IReadOnlyList<JsToken> tokens = JsTokenizer.Tokenize(Source);

        Assert.Equal<string>(["0x1F", "1_000", "1.5e-3", ".5", "10n", "0b11", ".5", "1"], [.. tokens.Where(static token => token.Kind == JsTokenKind.Number).Select(token => token.Text(Source))]);
        Assert.Equal(2, tokens[0].Line);
    }
}
