using System.Globalization;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The thinking-loop detector (row D-P8-71): the loop the local Qwen 3.6 35B-A3B fell into on 2026-12-04 trips it, in pieces as a
/// stream brings them; long ordinary reasoning and code with repeated braces never do.
/// </summary>
public sealed class ThinkingLoopTests
{
    [Fact]
    public void The_loop_seen_live_trips_it_within_a_few_hundred_sentences_and_ordinary_thinking_and_code_never_do()
    {
        var loop = new ThinkingLoop();
        string seen = "I need to read the module file.\n\nLet me read it.\n\nOK, I'm reading the module file now.\n\nLet me use the read command.\n\nAlright, I'll read the module file.\n\n";
        int pieces = 0;
        bool tripped = false;
        while (!tripped && pieces < 1_000)
        {
            // A stream brings a few characters at a time.
            foreach (string piece in seen.Chunk(7).Select(static chunk => new string(chunk)))
            {
                tripped |= loop.See(piece);
            }

            pieces++;
        }

        var reasoning = new ThinkingLoop();
        var code = new ThinkingLoop();
        bool ordinary = Enumerable.Range(0, 2_000).Any(i => reasoning.See(string.Create(CultureInfo.InvariantCulture, $"Step {i} compares the total {i * 7} with the limit. If it is higher, the entry {i} is refused. ")));
        bool braces = Enumerable.Range(0, 2_000).Any(i => code.See(string.Create(CultureInfo.InvariantCulture, $"if ($books[{i}].read -eq 'yes') {{\n    $count{i}++\n}}\n}}\n```\n")));

        Assert.True(tripped);
        Assert.InRange(pieces, 1, ThinkingLoop.Window);
        Assert.False(ordinary);
        Assert.False(braces);
    }
}
