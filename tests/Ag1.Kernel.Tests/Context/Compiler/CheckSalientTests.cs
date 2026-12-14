using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// The <c>check</c> row of §7.12.4's salient extractors (plan revision 55, E2; AC-4.27): the exit status, each failing
/// test once and the first diagnostic of each file, by the expressions of the verifier profiles; the keyword scorer
/// when the output names neither.
/// </summary>
public sealed class CheckSalientTests
{
    private const string Head = "exit code: 1\noutput: 900 bytes, sha256 00; the end of it:\n";

    public static TheoryData<string, string, string[]> Profiles => new()
    {
        {
            "dotnet",
            "  Failed Calc.Tests.Two_and_two_make_four [12 ms]\n  Passed Calc.Tests.One_and_one [1 ms]\nsrc\\Calc.cs(5,42): error CS1002: ; expected [App.csproj]\nsrc\\Calc.cs(9,1): error CS1513: } expected [App.csproj]\nFailed!  - Failed: 1, Passed: 1\n",
            ["Failed Calc.Tests.Two_and_two_make_four [12 ms]", "src\\Calc.cs(5,42): error CS1002: ; expected [App.csproj]"]
        },
        {
            "node",
            "  ✓ adds (2 ms)\n  ✕ subtracts (3 ms)\n  ● Calc › subtracts\nsrc/calc.ts(3,7): error TS2322: Type 'string' is not assignable\n",
            ["✕ subtracts (3 ms)", "● Calc › subtracts", "src/calc.ts(3,7): error TS2322: Type 'string' is not assignable"]
        },
        {
            "rust",
            "test calc::adds ... ok\ntest calc::subtracts ... FAILED\nsrc/lib.rs:4:5: error[E0308]: mismatched types\n",
            ["test calc::subtracts ... FAILED", "src/lib.rs:4:5: error[E0308]: mismatched types"]
        },
        {
            "go",
            "=== RUN   TestAdd\n--- FAIL: TestAdd (0.00s)\n    calc_test.go:9: got 0, want 4\n",
            ["--- FAIL: TestAdd (0.00s)", "calc_test.go:9: got 0, want 4"]
        },
        {
            "python",
            "tests/test_calc.py:7: AssertionError\nFAILED tests/test_calc.py::test_add - assert 0 == 4\n",
            ["FAILED tests/test_calc.py::test_add - assert 0 == 4", "tests/test_calc.py:7: AssertionError"]
        },
        {
            "cmake",
            "1/2 Test #1: adds .............   Passed    0.01 sec\n2/2 Test #2: subtracts ........***Failed    0.01 sec\n",
            ["2/2 Test #2: subtracts ........***Failed    0.01 sec"]
        },
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public void A_check_keeps_its_exit_status_its_failing_tests_and_its_first_diagnostic_of_each_file(string profile, string output, string[] expected)
    {
        IReadOnlyList<string> kept = SalientLines.For("check", Head + output);

        Assert.False(string.IsNullOrEmpty(profile));
        Assert.Equal(["exit code: 1", .. expected], kept);
    }

    [Fact]
    public void A_failing_test_is_kept_once_and_at_most_six_lines_in_all()
    {
        string output = string.Concat(Enumerable.Range(1, 9).Select(static test => $"--- FAIL: Test{test} (0.00s)\n--- FAIL: Test{test} (0.00s)\n"));

        IReadOnlyList<string> kept = SalientLines.For("check", Head + output);

        Assert.Equal(SalientLines.MaxLines, kept.Count);
        Assert.Equal(["exit code: 1", "--- FAIL: Test1 (0.00s)", "--- FAIL: Test2 (0.00s)", "--- FAIL: Test3 (0.00s)", "--- FAIL: Test4 (0.00s)", "--- FAIL: Test5 (0.00s)"], kept);
    }

    [Fact]
    public void Failing_tests_come_before_the_diagnostics_whatever_their_order_in_the_output()
    {
        IReadOnlyList<string> kept = SalientLines.For("check", Head + "src/lib.rs:4:5: error[E0308]: mismatched types\ntest calc::adds ... FAILED\n");

        Assert.Equal(["exit code: 1", "test calc::adds ... FAILED", "src/lib.rs:4:5: error[E0308]: mismatched types"], kept);
    }

    [Fact]
    public void A_check_whose_output_names_no_failing_test_and_no_diagnostic_is_left_to_the_keyword_scorer()
    {
        const string Output = "exit code: 0\noutput: 40 bytes; the end of it:\nBuild succeeded.\nwarning: the build is deprecated\n";

        Assert.Equal(SalientLines.For("other", Output), SalientLines.For("check", Output));
        Assert.Equal(["warning: the build is deprecated"], SalientLines.For("check", Output));
    }

    [Fact]
    public void An_expression_that_runs_out_of_its_time_counts_as_no_match()
    {
        // Overlapping alternatives backtrack exponentially on a line that does not end as the expression wants.
        var slow = new System.Text.RegularExpressions.Regex("^(?<test>(a|aa|aaa)+)$", System.Text.RegularExpressions.RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(1));
        var plain = new System.Text.RegularExpressions.Regex("^(?<test>a+)!$", System.Text.RegularExpressions.RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1));
        string line = new string('a', 64) + "!";

        Assert.Throws<System.Text.RegularExpressions.RegexMatchTimeoutException>(() => slow.Match(line));
        Assert.Null(SalientLines.Named([slow], line, "test"));
        Assert.Equal(new string('a', 64), SalientLines.Named([slow, plain], line, "test"));
    }

    [Fact]
    public void A_group_that_matched_nothing_names_nothing()
    {
        var optional = new System.Text.RegularExpressions.Regex("^x(?<test>y?)$", System.Text.RegularExpressions.RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1));

        Assert.Null(SalientLines.Named([optional], "x", "test"));
        Assert.Equal("y", SalientLines.Named([optional], "xy", "test"));
    }

    [Fact]
    public void The_first_line_alone_is_never_taken_for_a_failing_test()
    {
        // The first line is the exit status: a text of one line names no failing test, and the scorer decides.
        Assert.Equal(SalientLines.For("other", "FAILED tests/test_calc.py::test_add\n"), SalientLines.For("check", "FAILED tests/test_calc.py::test_add\n"));
        Assert.Empty(SalientLines.For("check", string.Empty));
    }
}
