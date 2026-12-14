using Ag1.Desktop.Presentation.Text;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// v11's greyscale highlighting (stage B): keywords, strings, comments, numbers and punctuation of the common languages, line
/// by line, with comments and strings that run over lines carried from one line to the next; an unknown language is plain.
/// </summary>
public sealed class CodeHighlighterTests
{
    [Fact]
    public void A_line_of_CSharp_is_split_into_keywords_names_strings_numbers_punctuation_and_a_comment()
    {
        int state = 0;
        const string Line = "var name = \"a\\\"b\"; return 42; // done";

        IReadOnlyList<CodeToken> tokens = CodeHighlighter.For("csharp").Line(Line, ref state);

        Assert.Equal(Line.Length, tokens.Sum(static token => token.Length));
        Assert.Equal(
            [("var", CodeTokenKind.Keyword), (" name ", CodeTokenKind.Plain), ("=", CodeTokenKind.Punctuation), (" ", CodeTokenKind.Plain), ("\"a\\\"b\"", CodeTokenKind.Quoted), (";", CodeTokenKind.Punctuation), (" ", CodeTokenKind.Plain), ("return", CodeTokenKind.Keyword), (" ", CodeTokenKind.Plain), ("42", CodeTokenKind.Number), (";", CodeTokenKind.Punctuation), (" ", CodeTokenKind.Plain), ("// done", CodeTokenKind.Comment)],
            tokens.Select(token => (Line.Substring(token.Start, token.Length), token.Kind)));
        Assert.Equal(0, state);
    }

    [Fact]
    public void A_comment_and_a_string_that_run_over_lines_carry_to_the_next_line()
    {
        CodeHighlighter highlighter = CodeHighlighter.For("py");
        int state = 0;

        IReadOnlyList<CodeToken> opening = highlighter.Line("text = \"\"\"first", ref state);
        int carried = state;
        IReadOnlyList<CodeToken> closing = highlighter.Line("last\"\"\" if True else None", ref state);

        Assert.Equal(CodeTokenKind.Quoted, opening[^1].Kind);
        Assert.NotEqual(0, carried);
        Assert.Equal(0, state);
        Assert.Equal((0, 7, CodeTokenKind.Quoted), (closing[0].Start, closing[0].Length, closing[0].Kind));
        Assert.Contains(closing, static token => token.Kind == CodeTokenKind.Keyword);

        int c = 0;
        CodeHighlighter js = CodeHighlighter.For("ts");
        Assert.Equal(CodeTokenKind.Comment, Assert.Single(js.Line("/* open", ref c)).Kind);
        Assert.Equal(CodeTokenKind.Comment, js.Line("still */ let x", ref c)[0].Kind);
        Assert.Equal(0, c);
    }

    [Fact]
    public void PowerShell_commands_keep_their_dashes_and_markup_names_its_tags()
    {
        int state = 0;
        const string Command = "Get-ChildItem -File | ForEach-Object { $_ }";
        IReadOnlyList<CodeToken> command = CodeHighlighter.For("powershell").Line(Command, ref state);
        Assert.Equal(("Get-ChildItem ", CodeTokenKind.Plain), (Command.Substring(command[0].Start, command[0].Length), command[0].Kind));
        Assert.Contains(command, static token => string.Equals(Command.Substring(token.Start, token.Length).Trim(), "ForEach-Object", StringComparison.Ordinal));

        const string Tag = "<Grid Margin=\"8\"></Grid>";
        IReadOnlyList<CodeToken> markup = CodeHighlighter.For("xaml").Line(Tag, ref state);
        Assert.Equal(["Grid", "Grid"], markup.Where(static token => token.Kind == CodeTokenKind.Keyword).Select(token => Tag.Substring(token.Start, token.Length)), StringComparer.Ordinal);
    }

    [Fact]
    public void An_unknown_language_is_one_plain_token_per_line()
    {
        int state = 0;
        CodeHighlighter highlighter = CodeHighlighter.For("brainfuck");

        Assert.True(highlighter.IsPlain);
        Assert.Equal([new CodeToken(0, 6, CodeTokenKind.Plain)], highlighter.Line("+[-]>.", ref state));
        Assert.Empty(highlighter.Line(string.Empty, ref state));
    }
}
