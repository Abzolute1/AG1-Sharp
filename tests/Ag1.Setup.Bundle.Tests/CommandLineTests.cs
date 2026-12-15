using System.Text;

namespace Ag1.Setup.Bundle.Tests;

/// <summary>
/// The wrapper's command line: <c>--extract-to</c> alone or not at all, everything else handed on; and the quoting of what is handed
/// on, checked against the rules Windows programs read their arguments by.
/// </summary>
public sealed class CommandLineTests
{
    [Fact]
    public void Arguments_without_the_switch_are_handed_on_unchanged()
    {
        BundleArguments parsed = BundleArguments.Parse(["--sandbox", "C:\\some folder", ""]);

        Assert.Null(parsed.Error);
        Assert.Null(parsed.ExtractTo);
        Assert.Equal(["--sandbox", "C:\\some folder", ""], parsed.PassThrough);
    }

    [Fact]
    public void The_switch_with_one_folder_is_the_headless_mode()
    {
        BundleArguments parsed = BundleArguments.Parse(["--extract-to", "C:\\out"]);

        Assert.Null(parsed.Error);
        Assert.Equal("C:\\out", parsed.ExtractTo);
        Assert.Empty(parsed.PassThrough);
    }

    [Theory]
    [InlineData("--extract-to")]
    [InlineData("--extract-to", "")]
    [InlineData("--extract-to", "a", "b")]
    [InlineData("x", "--extract-to", "a")]
    public void The_switch_used_any_other_way_is_a_usage_error(params string[] args)
    {
        BundleArguments parsed = BundleArguments.Parse(args);

        Assert.NotNull(parsed.Error);
        Assert.Null(parsed.ExtractTo);
        Assert.Empty(parsed.PassThrough);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("C:\\a b\\", "\"C:\\a b\\\\\"")]
    [InlineData("a\\\\\"b", "\"a\\\\\\\\\\\"b\"")]
    [InlineData("C:\\no\\spaces\\", "C:\\no\\spaces\\")]
    public void An_argument_is_quoted_only_when_it_must_be_and_reads_back_the_same(string argument, string expected)
    {
        var line = new StringBuilder();

        CommandLine.Quote(argument, line);

        Assert.Equal(expected, line.ToString());
        Assert.Equal([argument], Split(line.ToString()));
    }

    [Fact]
    public void The_program_is_quoted_and_each_argument_follows()
    {
        string line = CommandLine.Build("C:\\Temp\\AG1Sharp-Setup-x\\ag1s-setup.exe", ["--a", "b c"]);

        Assert.Equal("\"C:\\Temp\\AG1Sharp-Setup-x\\ag1s-setup.exe\" --a \"b c\"", line);
    }

    /// <summary>The C runtime's reading of arguments after the program name (the rules since 2008), for the round trip.</summary>
    private static List<string> Split(string line)
    {
        var arguments = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        bool any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\')
            {
                int run = 0;
                while (i < line.Length && line[i] == '\\')
                {
                    run++;
                    i++;
                }

                if (i < line.Length && line[i] == '"')
                {
                    current.Append('\\', run / 2);
                    if (run % 2 == 1)
                    {
                        current.Append('"');
                    }
                    else
                    {
                        quoted = !quoted;
                    }
                }
                else
                {
                    current.Append('\\', run);
                    i--;
                }

                any = true;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (c is ' ' or '\t' && !quoted)
            {
                if (any)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }

        if (any)
        {
            arguments.Add(current.ToString());
        }

        return arguments;
    }
}
