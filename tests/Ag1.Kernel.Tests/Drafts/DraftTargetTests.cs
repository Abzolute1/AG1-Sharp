using Ag1.Kernel.Turns;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>
/// The reader of a tool call's partial arguments (D-P8-65): it finds the member at the top of the object however the text is cut,
/// decoding every escape; it says nothing before the member's value is whole (a command, before its first line is); it never counts a
/// member of a nested value; it stays silent on what is not JSON; and whatever it is fed, it never throws, keeps a bounded value, and
/// gives the same answer for the same text in any fragments. The generated cases are test data.
/// </summary>
public sealed class DraftTargetTests
{
    private const string Replay = "(20261204,6203)";

    [Property(MaxTest = 3_000, Replay = Replay, Arbitrary = [typeof(DraftCaseArbitrary)])]
    public void The_member_at_the_top_is_found_in_any_fragments_and_not_before_its_value_is_whole(DraftCase c)
    {
        (string text, int closing) = c.Json();
        var reader = new DraftTarget(c.Member, c.FirstLine);
        int fed = 0;
        foreach (string fragment in c.Cut(text))
        {
            reader.Feed(fragment);
            fed += fragment.Length;
            if (!c.FirstLine && fed <= closing)
            {
                Assert.Null(reader.Target);
            }
        }

        Assert.Equal(Expected(c.Value, c.FirstLine), reader.Target);
        Assert.True(reader.IsDone);
    }

    [Property(MaxTest = 3_000, Replay = Replay, Arbitrary = [typeof(DraftCaseArbitrary)])]
    public void Any_text_is_read_without_a_throw_into_a_bounded_clean_target_the_same_in_any_fragments(DraftCase c)
    {
        foreach (string text in (string[])[c.Noise, c.Json().Text[..(c.Seed % (c.Json().Text.Length + 1))]])
        {
            var whole = new DraftTarget(c.Member, c.FirstLine);
            whole.Feed(text);
            var cut = new DraftTarget(c.Member, c.FirstLine);
            foreach (string fragment in c.Cut(text))
            {
                cut.Feed(fragment);
            }

            Assert.Equal((whole.Target, whole.IsDone), (cut.Target, cut.IsDone));
            if (whole.Target is { } target)
            {
                Assert.InRange(target.Length, 1, DraftTarget.MaxValue);
                Assert.Equal(target, target.Trim());
                Assert.DoesNotContain(target, static one => char.IsControl(one));
            }
        }
    }

    [Theory]
    [InlineData("""{"path":"src/main.js","content":"...""", "src/main.js")]
    [InlineData("""{"content":"{\"path\":\"no\"}","path":"yes.txt"}""", "yes.txt")]
    [InlineData("""{"edits":[{"path":"no"}],"path":"yes.txt"}""", "yes.txt")]
    [InlineData("""  {"path" : "a b\tc"}""", "a b c")]
    [InlineData("""{"path":"","path":"second.txt"}""", "second.txt")]
    [InlineData("""{"path":"half""", null)]
    [InlineData("""{"other":1,"path""", null)]
    [InlineData("""["path","a.txt"]""", null)]
    [InlineData("""{"path":"a\x.txt"}""", null)]
    [InlineData("""{"path":"line""" + "\n" + """two"}""", null)]
    [InlineData("""not json {"path":"a.txt"}""", null)]
    public void Examples_of_what_is_read_and_what_is_not(string text, string? target)
    {
        var reader = new DraftTarget("path");
        reader.Feed(text);

        Assert.Equal(target, reader.Target);
    }

    [Fact]
    public void A_commands_first_line_is_enough_and_a_blank_first_line_is_not()
    {
        var command = new DraftTarget("command", firstLine: true);
        command.Feed("""{"command":"npm test\n""");
        Assert.Equal("npm test", command.Target);

        var blank = new DraftTarget("command", firstLine: true);
        blank.Feed("""{"command":"\n  \ncd app\nnpm""");
        Assert.Equal("cd app", blank.Target);
    }

    [Fact]
    public void A_long_value_is_cut_and_a_deep_nesting_ends_the_reading_without_a_target()
    {
        var reader = new DraftTarget("path");
        reader.Feed("{\"path\":\"" + new string('a', 100_000) + "\"}");
        Assert.Equal(DraftTarget.MaxValue, reader.Target!.Length);

        var deep = new DraftTarget("path");
        deep.Feed("{\"x\":" + new string('[', 20_000));
        deep.Feed("],\"path\":\"a.txt\"}");
        Assert.Null(deep.Target);
        Assert.True(deep.IsDone);
    }

    /// <summary>What the reader should find: the value (cut to its limit) or, for a command, its first line that says something.</summary>
    private static string? Expected(string? value, bool firstLine)
    {
        if (value is null)
        {
            return null;
        }

        if (firstLine)
        {
            for (int index = 0; index < value.Length; index++)
            {
                if (value[index] is '\n' or '\r' && DraftTarget.Clean(Capped(value[..index])) is { } line)
                {
                    return line;
                }
            }
        }

        return DraftTarget.Clean(Capped(value));
    }

    private static string Capped(string value) => value.Length > DraftTarget.MaxValue ? value[..DraftTarget.MaxValue] : value;
}
