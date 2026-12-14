using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Design spec §7.12.4, AC-4.27: the stub's lines and their order, the preview, the salient lines each kind
/// of tool keeps, and that a stub is a function of the original result alone.
/// </summary>
public sealed class StubTests
{
    private const string Digest = "9f86d081884c7d659a2feae0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    [Fact]
    public void A_stub_has_its_lines_in_the_fixed_order()
    {
        string output = "exit code: 1\noutput: 4096 bytes, sha256 " + Digest + "\nbuilding\nerror CS0103: The name 'x' does not exist\nBuild FAILED.\n";

        string stub = StubText.For(new StubSource("art_0000000000000000000000000000002a", "shell", output, 4_096, Digest));

        Assert.Equal(
            StubText.Header + "\n"
            + "artifact: art_0000000000000000000000000000002a\n"
            + "tool: shell\n"
            + "size: 4096 bytes\n"
            + "sha256: " + Digest + "\n"
            + "preview: exit code: 1 output: 4096 bytes, sha256 " + Digest + " building error CS0103: The name 'x' does not exist Build FAILED.\n"
            + "salient:\n"
            + "  exit code: 1\n"
            + "  error CS0103: The name 'x' does not exist\n"
            + "  Build FAILED.\n"
            + StubText.Retrieval + "\n",
            stub);
    }

    [Fact]
    public void A_file_read_names_its_source_and_keeps_no_salient_lines()
    {
        string file = "file:src/app/Program.cs@sha256:" + Digest;

        string stub = StubText.For(new StubSource("art_1", "read", "path: src/app/Program.cs\nerror handling lives here\n", 2_000, Digest, file, "1-40"));

        Assert.Contains("source: " + file + " lines 1-40\n", stub, StringComparison.Ordinal);
        Assert.DoesNotContain("salient:", stub, StringComparison.Ordinal);
        Assert.True(stub.IndexOf("sha256: ", StringComparison.Ordinal) < stub.IndexOf("source: ", StringComparison.Ordinal));
        Assert.True(stub.IndexOf("source: ", StringComparison.Ordinal) < stub.IndexOf("preview: ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_preview_is_the_first_and_last_180_units_of_the_text_with_white_space_made_single()
    {
        string head = new('a', 200);
        string tail = new('z', 200);

        string preview = StubText.Preview(head + "\r\n\t  middle that is not shown \n\n" + tail);

        Assert.Equal(new string('a', 180) + " ... " + new string('z', 180), preview);
        Assert.Equal("one two three", StubText.Preview("  one\ttwo\r\n\r\nthree \n"));
        Assert.Equal(360, StubText.Preview(new string('x', 360)).Length);
        Assert.Equal(365, StubText.Preview(new string('x', 361)).Length);
    }

    [Fact]
    public void A_preview_never_cuts_a_character_in_half()
    {
        // 179 letters, then a character of two units across the cut; and the same at the other end.
        string text = new string('a', 179) + "\U0001F600" + new string('m', 400) + "\U0001F600" + new string('z', 179);

        string preview = StubText.Preview(text);

        Assert.Equal(new string('a', 179) + " ... " + new string('z', 179), preview);
        Assert.DoesNotContain(preview, static c => char.IsSurrogate(c));
    }

    [Fact]
    public void A_command_keeps_how_it_ended_and_its_last_failing_lines()
    {
        string output = "exit code: 2\noutput: 900 bytes, sha256 x\n" + string.Concat(Enumerable.Range(1, 9).Select(static n => $"step {n} ok\nerror {n}: something failed\n")) + "done\n";

        IReadOnlyList<string> salient = SalientLines.For("shell", output);

        Assert.Equal(["exit code: 2", "error 5: something failed", "error 6: something failed", "error 7: something failed", "error 8: something failed", "error 9: something failed"], salient, StringComparer.Ordinal);
        Assert.Equal(salient, SalientLines.For("job", output), StringComparer.Ordinal);
        Assert.Equal(["exit code: 0"], SalientLines.For("shell", "exit code: 0\noutput: 12 bytes, sha256 x\nall good\n"), StringComparer.Ordinal);
        Assert.Empty(SalientLines.For("shell", string.Empty));
    }

    [Fact]
    public void A_search_keeps_its_count_and_its_first_three_matches()
    {
        string grep = "12 matching lines; 40 files searched\na.cs:1: one\nb.cs:2: two\nc.cs:3: three\nd.cs:4: four\n";

        Assert.Equal(["12 matching lines; 40 files searched", "a.cs:1: one", "b.cs:2: two", "c.cs:3: three"], SalientLines.For("grep", grep), StringComparer.Ordinal);
        Assert.Equal(["2 paths", "src/a.cs", "src/b.cs"], SalientLines.For("find", "2 paths\nsrc/a.cs\nsrc/b.cs\n"), StringComparer.Ordinal);
    }

    [Fact]
    public void Any_other_result_keeps_its_six_best_lines_by_keyword_in_their_order()
    {
        string text = string.Join('\n',
            "plain line",                               // 0
            "warning: slow",                            // 2
            "expected 3 but the actual value was 4",    // 4 (one class)
            "error: the build failed",                  // 7
            "warning: slow",                            // a repeat, counted once
            "this API is deprecated",                   // 9
            "stale cache entry",                        // 4
            "a required field is missing",              // 4
            "ERROR again and a WARNING",                // 9
            "panic in worker",                          // 7
            "another plain line");

        IReadOnlyList<string> salient = SalientLines.For("ls", text);

        // Seven lines score; the weakest (the warning) is the one left out.
        Assert.Equal(
            ["expected 3 but the actual value was 4", "error: the build failed", "this API is deprecated", "stale cache entry", "ERROR again and a WARNING", "panic in worker"],
            salient,
            StringComparer.Ordinal);
    }

    [Fact]
    public void Beside_strong_evidence_weak_lines_are_left_out()
    {
        string text = "warning: slow\nexpected 3\nroot cause: the contract of Parse was broken\nerror: failed\nstale\n";

        Assert.Equal(["root cause: the contract of Parse was broken", "error: failed"], SalientLines.For("edit", text), StringComparer.Ordinal);
        Assert.Empty(SalientLines.For("ls", "nothing\nof note\n"));
    }

    [Fact]
    public void A_kept_line_is_at_most_700_units_and_a_stub_depends_on_nothing_but_its_source()
    {
        string longLine = "error: " + new string('x', 2_000);
        var source = new StubSource("art_7", "ls", longLine + "\n", 2_100, Digest);

        string stub = StubText.For(source);

        Assert.Equal(SalientLines.MaxLineUnits, Assert.Single(SalientLines.For("ls", longLine)).Length);
        Assert.Equal(stub, StubText.For(source with { }));
        Assert.StartsWith(StubText.Header + "\n", stub, StringComparison.Ordinal);
        Assert.EndsWith(StubText.Retrieval + "\n", stub, StringComparison.Ordinal);
    }
}
